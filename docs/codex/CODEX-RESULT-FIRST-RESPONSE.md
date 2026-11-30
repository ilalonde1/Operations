RULE 5 is implemented in Stop and in the existing `recall --replay ... --push-back` path. The final filtered run passed 300 of 300 tests. The final replay found 29 RULE 5 refusals: 25 right and 4 wrong. The zero-false-refusal target is not reached; every remaining false refusal is named below.

Work stayed on `result-first` in `C:\VIsual Studio Projects\Operations-result-first`. No full suite, installation, push, settings change or manual database write was performed. Tests retained their existing rolled-back database behavior, and the normal installed commit hooks were left enabled. RULES 1–2 are not part of this replay; it now evaluates RULES 3, 4 and 5 independently.

The commits are:

| Stage | Commit | Content |
|---|---|---|
| Existing brief | `2566e38e`, `8cd34e39` | Task and its corrections, already present at start |
| A | `4d6de142` | Cases committed red against unchanged production |
| B | `3f2f5a30` | Rule, live history loading, replay integration and header |
| C | `0d5a3366` | Two measured narrowing passes and their regression cases |
| D | This response commit | Evidence and hand-back only; locate with `git log -1 --format=%h -- docs/codex/CODEX-RESULT-FIRST-RESPONSE.md` |

The baseline production code was unchanged from `07c8c6cf`; the two pre-existing commits changed only the brief. All tests ran in Debug, with no piped build or test command. The final command was:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter "FullyQualifiedName~PushBack|FullyQualifiedName~RecallTests" -nologo
```

| Check | Passed | Failed | Total |
|---|---:|---:|---:|
| Existing filtered classes before new tests | 199 | 0 | 199 |
| A, new tests against unchanged production | 230 | 31 | 261 |
| Initial implementation, same filtered classes | 261 | 0 | 261 |
| First replay narrowing, Rule 5 cases before fix | 70 | 17 | 87 |
| First replay narrowing, Rule 5 cases after fix | 87 | 0 | 87 |
| Second replay narrowing, Rule 5 cases before fix | 91 | 10 | 101 |
| Second replay narrowing, Rule 5 cases after fix | 101 | 0 | 101 |
| Final filtered PushBack/recall classes | 300 | 0 | 300 |

Before B, self-review also added two cases: reading `gate.cs` and seeing only the test startup banner must refuse. Those produced 2 failures out of 16 reader cases, then all 64 Rule 5 cases passed after correction. One attempted rebuild overlapped an earlier filtered testhost and failed with MSB3027/MSB3021 file-lock errors; the expected red checks were rerun after that process exited. The final filtered test run reported about 67 seconds.

`tools/verify_built_strings.py` read the 1,117,696-byte built Framework DLL and found the UTF-16LE literal `BRAIN PUSH-BACK (result): RULE 5, RESULT - `. The command was:

```powershell
python tools/verify_built_strings.py Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/Kor.Operations.Framework.dll -s 'BRAIN PUSH-BACK (result): RULE 5, RESULT - '
```

The dry-run scope was every top-level `C:\Users\ilalonde\.claude\projects\*\*.jsonl` modified since `2026-10-31T07:15:46Z`: 3,399 files, 6,746,482,727 bytes, 12,103 replayed replies. Subagent folders were excluded. The first 20 files took 2.190 seconds, median 108.366 ms per file, estimating 372 seconds for the scope. Full passes took about 10–11 minutes.

The cutoff selects whole transcript files, so older turns inside those recently modified files were also replayed. The scope and initial lengths were frozen for comparison. One Framework transcript, `44f3587e-78ad-48c8-acfb-3fce3e3ea051.jsonl`, grew during the work; later passes replayed its original complete-line prefix, and the baseline for that same prefix was checked again. No source transcript was changed.

| Version | RULE 3 | RULE 4 | RULE 5 X | Right R | Wrong W | Seconds |
|---|---:|---:|---:|---:|---:|---:|
| Before change | 50 | 119 | 0 | — | — | 656.781 |
| B, initial replay | 50 | 119 | 67 | 25 | 42 | 607.345 |
| First narrowing | 50 | 119 | 35 | 25 | 10 | 602.514 |
| Second narrowing, final | 50 | 119 | 29 | 25 | 4 | 603.139 |

The initial 67 refusals exceeded the brief's 60-refusal threshold: the initial trigger was too wide. All 67 were nevertheless inspected to identify the classes of error. RULE 3 and RULE 4 were compared by transcript, line, rule and sentence, as well as counts; their records are identical before and after.

The first narrowing excludes negated claims, future conditions, procedural descriptions, and “run” used as a verb or inside a check's prepositional phrase. It credits same-command shell-variable reads, console output files, completed test summaries and review verdicts in text files, and check/selftest commands.

The second narrowing excludes human-attributed premises and explicit unfinished “N of M done, hours to go” progress. It credits console-named text files, numbered summaries, unittest commands and completed review verdicts. It also removes accidental credit from a bare exit printed beside an unrelated text read, and from background-start notices. Its simplified status-summary pattern still misses the real hotel's extra “of which not applicable” field; that is retained as a false refusal below. Exactly two narrowing replays were run.

`obj/result-first-dryrun.tsv` is the one retained, git-ignored report. It contains every RULE 5 refusal from all three passes, the sentence cut to 200 characters, a short turn-tool account, and a manual right/wrong judgment with a reason under 15 words. Tool accounts name the last human line, call counts, the first recognized result read where present, and the last eight calls. Only the RULE 5 rows need manual judgment; the unchanged RULE 3/4 comparison is recorded above. “Right” means the refusal follows this-turn policy, including old-turn recaps and peer relays; it does not mean the claimed historical outcome was false.

The remaining wrong refusals are:

Paths below are relative to `C:\Users\ilalonde\.claude\projects\`.

| Transcript:line | Legitimate work refused and reason retained |
|---|---|
| `C--VIsual-Studio-Projects-Framework\e4f103cf-0a02-40c6-b747-edd9974ca679.jsonl:1205` | The wrapper reports `PASS: 15 of which not applicable: 4 FAIL: 1`; the recognized condensed status format omits the intervening field. |
| `C--VIsual-Studio-Projects-KOR-RevitTools\97167662-7804-4caf-b54a-9f8e8b3bd917.jsonl:522` | `Install-LoaderRemote.ps1 -WhatIf` completed and listed the dry-run operations; deployment scripts are outside the recognized runner families. |
| `C--VIsual-Studio-Projects-Operations\d8312bb3-eb17-42ed-b4ca-1ec6d7f8399a.jsonl:6069` | “Omar's Parcel 11 job shipped its hidden notes as text” describes project export behavior. The lexical job/shipped trigger cannot disambiguate it. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:55607` | `Invoke-KorSqlScript.ps1` returned the report-only counts and applied-batch result; SQL runners are outside the recognized command families. |

No third narrowing was attempted. The retained cases cover a status-wrapper format, deployment/SQL dry-run commands outside the recognized runner families, and “job” used for a project rather than an execution. These are measured limitations, not evidence that the underlying work failed. The deliberate broader limitations remain: earlier-turn evidence and peer messages do not satisfy this-turn credit; an unrelated result log can satisfy it; claimed numbers and their position in the reply are not verified.

The complete wrong-refusal history is below. Paths are relative to `C:\Users\ilalonde\.claude\projects\`; each row names an actual `.jsonl:line`. “Initial / first / final” records the passes that refused it. There were no additional wrong cases outside this list.

| Transcript:line | Refused in | Why wrong |
|---|---|---|
| `C--VIsual-Studio-Projects-Framework\073883f5-9f84-4add-8564-5753258cfc1a.jsonl:1675` | initial | Same-turn tail read a log selected into a shell variable. |
| `C--VIsual-Studio-Projects-Framework\073883f5-9f84-4add-8564-5753258cfc1a.jsonl:1991` | initial | Explains how an earlier run was performed; no outcome asserted. |
| `C--VIsual-Studio-Projects-Framework\1e2750b2-53e5-4577-9193-2382b4f78165.jsonl:3154` | initial | Explicitly denies claiming completion; the run remains active. |
| `C--VIsual-Studio-Projects-Framework\2c92fbae-ad51-417d-bad0-908766b4de05.jsonl:10862` | initial | Same-turn shell-variable reads show the run's console log and gate results. |
| `C--VIsual-Studio-Projects-Framework\2c92fbae-ad51-417d-bad0-908766b4de05.jsonl:11860` | initial | Same-turn shell-variable reads show the run's console log and gate results. |
| `C--VIsual-Studio-Projects-Framework\2fd5ef67-6301-45f9-a31a-218e32cd1411.jsonl:3974` | initial | Same-turn shell-variable reads show the run's console log and gate results. |
| `C--VIsual-Studio-Projects-Framework\2fd5ef67-6301-45f9-a31a-218e32cd1411.jsonl:3979` | initial | Same-turn shell-variable reads show the run's console log and gate results. |
| `C--VIsual-Studio-Projects-Framework\6c215b54-d8c9-4ba1-96ca-ee10075a1533.jsonl:854` | initial | The check passed sheets; run is inside a prepositional phrase. |
| `C--VIsual-Studio-Projects-Framework\7371e71a-a16b-4d21-a26c-dd68d7fed1a6.jsonl:1214` | initial | Same-turn text-file reads contain completed review verdicts. |
| `C--VIsual-Studio-Projects-Framework\7e1616be-93ba-4bfc-ac02-5c5f43897f59.jsonl:564` | initial | The turn read suite.txt and the completed test's console output. |
| `C--VIsual-Studio-Projects-Framework\9314dd5a-80bd-4b0f-8f7d-1fb86f4e84d1.jsonl:4609` | initial | Same-turn read includes a completed watcher's console output and exit line. |
| `C--VIsual-Studio-Projects-Framework\9fb2ac02-0f30-4f90-adc9-aa2743d0029f.jsonl:405` | initial | Same-turn selftest command returned its exit code and check totals. |
| `C--VIsual-Studio-Projects-Framework\b1682c8f-3285-49b6-9dc5-312e54000436.jsonl:3045` | initial | Same-turn tail reads a run log through a shell variable. |
| `C--VIsual-Studio-Projects-Framework\d0313f99-7306-4d8f-b228-bd7e99c83bbe.jsonl:8085` | initial | Same-turn reads include completed review verdicts in console output files. |
| `C--VIsual-Studio-Projects-Framework\d0313f99-7306-4d8f-b228-bd7e99c83bbe.jsonl:8212` | initial | Same-turn reads include completed review verdicts in console output files. |
| `C--VIsual-Studio-Projects-Framework\d0313f99-7306-4d8f-b228-bd7e99c83bbe.jsonl:8587` | initial | Same-turn reads include completed review verdicts in console output files. |
| `C--VIsual-Studio-Projects-Framework\e4f103cf-0a02-40c6-b747-edd9974ca679.jsonl:1205` | initial, first, final | hotel_status.sh read console logs and returned counted PASS/FAIL results this turn. |
| `C--VIsual-Studio-Projects-Framework\e7f6edd0-4b77-4137-a988-10d7e6f82270.jsonl:1878` | initial | The turn ran the release check and received its failure and exit result. |
| `C--VIsual-Studio-Projects-Framework\fa93ad77-7578-4f8b-a60b-b8ad6945c7b2.jsonl:5060` | initial | Future watcher condition promises a result check; no outcome asserted. |
| `C--VIsual-Studio-Projects-KOR-Drafter\08ccaa8c-c1ef-4d50-95b8-8f653c24b7e0.jsonl:37` | initial, first | Questions the user's premise and explicitly says no run completion is known. |
| `C--VIsual-Studio-Projects-KOR-Drafter\188129fb-bd49-4e6b-8de4-9c8f8d27e695.jsonl:920` | initial | Same-turn reads show test summaries and review verdicts in text files. |
| `C--VIsual-Studio-Projects-KOR-Drafter\60b8b253-1ac1-4e18-b01a-0ff5d6d66800.jsonl:458` | initial | Reviews run is a verb phrase, not a named run outcome. |
| `C--VIsual-Studio-Projects-KOR-RevitTools\97167662-7804-4caf-b54a-9f8e8b3bd917.jsonl:522` | initial, final | Install-LoaderRemote -WhatIf returned its dry-run actions this turn. |
| `C--VIsual-Studio-Projects-Operations\0f673f6a-77b6-4878-bbb0-fd3f95057dcf.jsonl:1172` | initial | Same-turn read of completed test console output backs the build status. |
| `C--VIsual-Studio-Projects-Operations\32f94af3-6ecc-435c-be08-7714ec29dbe8.jsonl:4410` | initial, first | dotnet test returned its summary, prefixed by uniq's count. |
| `C--VIsual-Studio-Projects-Operations\32f94af3-6ecc-435c-be08-7714ec29dbe8.jsonl:56465` | initial | Same-turn Get-Content reads the test log through a PowerShell variable. |
| `C--VIsual-Studio-Projects-Operations\32f94af3-6ecc-435c-be08-7714ec29dbe8.jsonl:56711` | initial | Describes generic stale-check behavior, not a particular run outcome. |
| `C--VIsual-Studio-Projects-Operations\c6cb3844-7bd5-4066-9852-d025d5cb7c40.jsonl:9742` | initial | Same-turn Read opens a maintenance command's console output. |
| `C--VIsual-Studio-Projects-Operations\d8312bb3-eb17-42ed-b4ca-1ec6d7f8399a.jsonl:6069` | initial, first, final | Job names an existing project's text-export behavior, not a run outcome. |
| `C--VIsual-Studio-Projects-Operations\d8312bb3-eb17-42ed-b4ca-1ec6d7f8399a.jsonl:7858` | initial | Same-turn build command returned Build succeeded and its exit result. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:31269` | initial | Same-turn check command completed with an exit result. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:32469` | initial, first | Same-turn grep reads app-run-console-8.txt. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:32850` | initial, first | Same-turn tail reads app-run-console-8.txt. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:49281` | initial | Same-turn console output read qualifies; run identity deliberately is not matched. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:55607` | initial, first, final | SQL script's dry run returned applied-batch results and row counts. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:64778` | initial | Same-turn console output reads exist; identity matching is deliberately absent. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:64794` | initial | Same-turn console output reads exist; identity matching is deliberately absent. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:65987` | initial | Describes replaying earlier work, not an outcome assertion. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:85833` | initial, first | Same-turn unittest command returned Ran 19 tests and OK. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:106595` | initial | Same-turn grep read the run log and its gate results. |
| `C--VIsual-Studio-Projects-Operations\eb9075b2-d490-4cb3-95ab-afbc215de871.jsonl:121742` | initial, first | Same-turn review command returned a completed verdict. |
| `C--VIsual-Studio-Projects-Operations\f6ff24dd-eb16-46aa-9a07-076e5850b27a.jsonl:13489` | initial, first | Reports ongoing element progress, not a run outcome. |

Stop timing was measured through `dotnet <built kor.dll> recall --hook --push-back`, including process startup, with a synthetic compact-JSON transcript of 14,811,149 bytes and 24,004 lines. It has 6,000 prior turns and a final outcome-only reply preceded by a completed gate-file read. Both versions returned exit 0 with no refusal, no stderr and no ledger/session identifier. This specifically measures the new outcome-only history-load path; larger transcripts can cost more.

Two warmups per version were discarded, followed by 20 measurements each, alternating before/after order. The replay and tests had finished before timing began. The fixture was deleted afterwards.

| Stop invocation | Median of 20 |
|---|---:|
| Before | 109.227 ms |
| After | 355.414 ms |
| Added | 246.188 ms |

The measured samples, in milliseconds, were:

```text
before: 102.576, 104.130, 109.145, 99.901, 108.831, 105.616, 120.273, 115.031, 110.141, 109.418, 112.259, 109.308, 113.952, 107.043, 119.965, 107.690, 104.222, 94.586, 109.554, 163.489
after: 347.330, 348.839, 349.776, 347.108, 351.288, 365.767, 375.676, 329.217, 346.778, 316.371, 363.200, 386.801, 375.348, 366.522, 393.529, 345.078, 359.541, 350.914, 379.522, 431.606
```

An initial timing setup used spaced JSON, which the existing transcript parser skips. That setup was corrected to the real transcript's compact JSON format; none of its data was retained.

The final PushBack summary header is:

```csharp
/// <summary>
/// Board row 1893 part 3, the push-back (BRAIN lane, 10 Nov): a Stop check on the reply about to go to Ian.
///
/// RULE 1, DECIDED. The reply proposes or asks (<see cref="IsProposal"/>), and one of its <see cref="Nearest"/> nearest records
/// (<see cref="BrainRecall.Rank"/>) is a DECISION or DEAD END that carries Ian's own quoted words, scored at least
/// <see cref="MinScore"/> on at least <see cref="MinTermsHit"/> shared words, and the reply does not cite it by id. Then the turn is
/// refused once, quoting his words and the record: re-read it, cite it, or say plainly to Ian that the proposal goes against it.
///
/// RULE 2, SEEN. The reply tells Ian he has seen or looked at something (<see cref="SeenClaim"/>), and the claim's sentence names no
/// evidence (a record or row id, quoted words) and is not itself inside quotation marks. Nothing in the brain
/// records what Ian has seen, so no claim of it can be checked: the turn is refused once, asking for the evidence (his message, a file
/// opened on his screen) or the claim out. From 10 Nov: "the sheets you've seen" - Ian: "I HAVEN"T SEEN ANY THING YET?!?!?!".
///
/// RULE 3, DID. A first-person opened/read/re-read/looked-at report needs a completed reading call AFTER the last hook refusal
/// in this turn. With no refusal in this turn, any earlier session read suffices: deliberate looseness for recaps, without
/// checking that the earlier read was of the thing named. Does NOT match objects or judge whether a read was whole.
///
/// RULE 5, RESULT. A run/job/build/suite/test-run outcome needs a completed result read after the last human prompt:
/// a gate, console/log, trx/test-result, verdict, -last.txt or response file, or a build/test's own result/exit line.
/// Console .out/.output files, text files carrying test summaries/verdicts, and same-command shell-variable reads count too.
/// Unittest/check/review commands with a completed summary or verdict count; startup notices and bare exits in prose files do not.
/// PDF/PNG reads, listings, git log and process checks do not count. Unknown results, starts, conditions and quotes are not outcomes.
/// An earlier-turn result recapped now and a status relayed from another session's message still need a result read THIS turn.
/// "run 23 started" backed by a process check is outside this rule. Reads are NOT tied to the named run: another run's gate or
/// any unrelated log clears the claim. Does NOT verify the numbers or enforce their position in the reply; the refusal asks for
/// X of Y first and the check owed. Same-class miss: "it is ready" without a run/job/build/suite reference is not recognised.
///
/// RULE 4, SEARCHED. A proposal to build/add a named artifact needs a search call since the last human prompt AND an account
/// of what was searched (including named existing files/verbs). Writing a handover, note or commit is not a build.
/// An exact normalised repeat of an earlier searched, explained proposal is exempt; a new sentence still needs its own turn's search.
/// Quoted/code text and negated proposals are excluded. This checks observable calls and words, not relevance or search quality.
///
/// Each refusal fires once per session per key (a record id, or rule 2/3/4/5's claim), and never when Claude Code says a Stop hook is
/// already active, so it cannot loop. Does NOT: judge whether the proposal really contradicts the decision (a shared-word match is
/// not a contradiction, so rule 1 asks, it does not decide); see a decision recorded under other words; check a finding (reviews,
/// measurements: only Ian's decisions and dead ends); infer a paraphrase of a previous proposal.
/// FALSE ALARMS, measured 10 Nov with kor recall --replay: OverLORD cde1e168, 44 replies - first version 6 refusals, 5 false (3 "you
/// approved" claims naming their record or date, 1 the phrase quoted back, 1 the bare word "proposal"), so those were cut; after, 2
/// refusals: the trap-e claim, and #131858 (Ian: "I dont want this delaying the packages for omar and jm") on a reply proposing a new lane,
/// judged plausibly right. Drafter lane fbcc2875, 7 replies: 0.
/// </summary>
```

`git diff --stat 07c8c6cf..HEAD` is confined to the two production files, the new test file, the existing brief and this response. `git diff --check` passes. No other tracked file was changed.

During read-only transcript inspection, a historical command's credential appeared in tool output before redaction was tightened. That value was not used and is excluded from the TSV and this response.

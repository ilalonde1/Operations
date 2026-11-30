# Resume freshness response — board row 1560

Implemented in `C:\VIsual Studio Projects\Operations-resume-freshness`, branch `resume-freshness`.
No push, installation, deployment, hook-file edit or persistent settings change.

## Commits and scope

| Commit | Contents |
|---|---|
| A: `e3a0e001` | New `ResumeFreshnessTests`, run against the base implementation before any production change. |
| B: `69df2d30` | Database-clock age query, reminder in the existing ask, fault propagation/logging, offline replay estimate. |
| C: this response commit (`docs: record resume freshness verification and limits`) | This hand-back; its hash is the commit containing this file. |

The initial HEAD was `26a7340e`, whose entire difference from `7713e44b` was the supplied brief.
Thus the baseline build and red run used exactly the production source at `7713e44b`, without switching
worktrees or branches. A contains tests only. `CaptureTests.cs`, `TurnCaptureTests.cs`, and `K4Tests.cs`
are unchanged against `7713e44b`.

Prior-art searches covered `tools/`, `docs/codex/`, and `../KOR.Drafter/db/tools/` for resume freshness,
save-gap percentiles, replay and hook timing. The brief already identified the existing paths;
`SessionCapture`, `TurnCapture`, `BrainEvents`, the CLI replay, `ContextTranscript`, and `K4Tests`
provided the implementation and test patterns. The earlier propose-after-search response provided a
20-run timing precedent. No second hook or capture implementation was built.

The installed post-commit hook invokes `capture-git`, which would commit a database event. Each local
commit therefore used command-scoped `git -c core.hooksPath=NUL commit`; no hook or Git config file
was changed. All test writes used `BrainDb.OpenRolledBack()` with made-up sessions and a `zz-test-`
module. The measurement outside tests was SELECT-only.

## Result

`BrainStore.ResumeAge` makes one round trip on the caller's connection and transaction. It measures
the newest qualifying save of this session, regardless of module, or the oldest session-start when
there is no save. Test states and compactions are excluded. Both timestamps are compared to
`SYSDATETIMEOFFSET()` inside SQL; the client clock does not determine live resume freshness.

Only an already-due ask reads this age, before inserting its capture-ask. More than 15 minutes adds
one line with whole minutes and the module-specific `kor state --file` command. Commit and turn
reasons still share one block and one capture-ask event. No-work turns, records satisfying the turn
ask, missing session IDs, and the existing continuation guards retain their behavior.

A freshness exception travels on `Decision.FreshnessError` to `CaptureCheck`, which now receives
`hookErrorLog` and calls `LogHookError`. The reminder is omitted and the existing ask continues.

## Tests: red then green

Only the two classes explicitly named by the user and the new class were run. Both runs used:

```powershell
dotnet test 'Kor.Operations.Framework.Tests\Kor.Operations.Framework.Tests.csproj' -c Debug -nologo --filter 'FullyQualifiedName~.ResumeFreshnessTests.|FullyQualifiedName~.CaptureTests.|FullyQualifiedName~.TurnCaptureTests.' --logger 'trx;LogFileName=resume-base.trx' --results-directory 'TestResults\resume-freshness'
dotnet test 'Kor.Operations.Framework.Tests\Kor.Operations.Framework.Tests.csproj' -c Debug -nologo --filter 'FullyQualifiedName~.ResumeFreshnessTests.|FullyQualifiedName~.CaptureTests.|FullyQualifiedName~.TurnCaptureTests.' --logger 'trx;LogFileName=resume-after.trx' --results-directory 'TestResults\resume-freshness'
```

The commands were not piped. Live KorStandards was reachable; no tests were skipped.

| Class | Base passed / failed | After passed / failed |
|---|---:|---:|
| CaptureTests | 139 / 2 | 141 / 0 |
| TurnCaptureTests | 51 / 0 | 51 / 0 |
| ResumeFreshnessTests | 7 / 20 | 27 / 0 |
| Total | 197 / 22 | 219 / 0 |

**20 new cases were red at base; all 27 new cases are green after.** The seven cases already green
at base are preservation checks, not evidence of a newly fixed failure.

| New case (each theory input counted separately) | Base → after |
|---|---|
| Real save 16 minutes old, turn diagnosis | Red → green |
| Real save 14 minutes old, block without reminder | Green → green |
| No work, save 60 minutes old, no block | Green → green |
| Newest `kor state` save 0 minutes old | Green → green |
| Newest `kor state` save 16 minutes old | Red → green |
| Newest `kor-brain` save 1 minute old | Green → green |
| Newest `kor-brain` save 16 minutes old | Red → green |
| Interactive commit plus turn reason: one block, marker and reminder | Red → green |
| `sdk-cli` / `claude -p`: commit still asks, no turn reasons, reminder present | Red → green |
| No transcript on continuation; unreadable turn on continuation; no session: no DB access | Green → green |
| Already asked: normal and continuation Stop both allow despite stale resume | Red → green |
| Never saved, oldest session-start 16 minutes ago (also a newer start) | Red → green |
| Never saved, oldest session-start 14 minutes ago | Green → green |
| Never saved, no session-start | Green → green |
| Fresh test-state row does not clear old real save | Red → green |
| Fresh compaction row does not clear old real save | Red → green |
| Fresh other-session row in same module does not clear old real save | Red → green |
| Record clears turn ask, but a later commit still gets the stale reminder | Red → green |
| Real SQL error 208 preserves base ask, marker and logged exception | Red → green |
| Real SqlClient timeout -2 preserves base ask, marker and logged exception | Red → green |
| Real query sees caller's uncommitted save; 20 timing reads | Red → green |
| Replay successful `kor state` clears estimate | Red → green |
| Replay successful `kor_brain.py state` clears estimate without `brain.LaneState` output | Red → green |
| Replay failed save does not clear estimate | Red → green |
| Replay `--test` save does not clear estimate | Red → green |
| Replay echoed save command does not clear estimate | Red → green |
| Replay nonzero exit text does not clear estimate | Red → green |

Explicit past `WrittenAtUtc` and `AtUtc` values computed from the server clock were accepted by the
real tables. No timestamp seam was needed. Tests use different save ages to represent the same
save immediately after writing and after 16 minutes; they do not wait 16 minutes.

The fault seam executes SQL on the **same BrainDb instance** used by Check: a SELECT from a nonexistent
table (208), or `WAITFOR DELAY '00:00:03'; SELECT 1` with a one-second command timeout (-2).
Both prove `XACT_STATE() = 1`, exactly one real capture-ask row, the exact base reason text, and a
`SqlException` entry in the supplied hook log. This is a real server error and a real client timeout,
not merely a fabricated exception. No extra connection or transaction is opened for freshness.

The two unchanged base failures were `LiveCaptureGitCheckoutAndMergeWriteTheirKinds` (null readback)
and `LiveAPowerShellBuildAndAFailedPowerShellTestAreCaptured` (SQL deadlock victim). Both passed in
the after run. They are not counted as freshness fixes.

**Full Kor.Operations.Framework.Tests suite: NOT RUN. `kor testdiff`: NOT RUN.** The user explicitly
overrode those steps because another job's suite is running on this PC and concurrent suites collide
in the live database. The coordinator will run the full suite alone afterwards. `K4Tests` and the
separately named `TurnAskLiveTests` were also not run under the user's narrower class allowlist;
their source files were left unchanged. No whole-solution build was run.

## Timings

Debug CLI build succeeded. The built Framework assembly contains the UTF-16 reminder literal.
Each hook sample launched this worktree's `Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.exe`
with `capture-check --hook --module zz-test-resume-timing`, a unique made-up session and no transcript.
All 40 runs exited zero with empty stdout/stderr. They cannot reach an ask: the session has no marker
or own commits, and there is no turn. No capture-ask was committed by the timing runs.

| Measurement | Count | Median | Minimum | Maximum |
|---|---:|---:|---:|---:|
| Base no-ask hook | 20 processes | 572.8178 ms | 542.7229 ms | 2268.1086 ms |
| Changed no-ask hook | 20 processes | 565.4335 ms | 536.5306 ms | 1027.5733 ms |
| New query, rollback-only caller with a real stale save | 20 reads | 32.919 ms | 25.226 ms | 40.076 ms |

Medians average the 10th and 11th sorted observations. The -7.3843 ms hook difference is not a
speedup claim on this shared machine. The no-ask path never reaches the new query; its added cost
on an actual ask is measured separately above.

Local ignored evidence: `TestResults/resume-freshness/resume-{base,after}.trx`,
`measure-hook.ps1`, and `timing-{base,after}.json`. Query timings are in the after TRX test output.

## Offline replay

Ran this worktree's Debug `kor.exe capture-check --replay` separately on these two real transcripts
under `C:/Users/ilalonde/.claude/projects/C--VIsual-Studio-Projects-Operations/`:

| Transcript filename | Turns | Existing turn asks | Asks carrying stale reminder estimate |
|---|---:|---:|---:|
| `1df6ab77-90a3-489c-abfb-bce203b5a7f4.jsonl` | 18 | 3 | 1 |
| `b29f5df2-ed21-42c4-ad03-502eef4071fc.jsonl` | 37 | 5 | 2 |

Both returned zero, with zero unreadable transcripts. Evidence is in
`TestResults/resume-freshness/replay-{1df6ab77,b29f5df2}.jsonl`.

**These are transcript-clock estimates, not database-clock measurements or proof of saved rows.**
Replay uses completed, non-failing, non-test save commands and their result timestamps, or the first
dated prompt if no save was seen. It recognizes both writers without requiring `brain.LaneState`
in their output, retains save history before `--since`, and limits saves to those visible at the
Stop being evaluated. Per-turn JSON adds `resume_stale` and `resume_clock: "transcript"`.
Replay never accesses the database and still does not replay commit asks. Live Check infers no
saves from transcript commands; only a qualifying database row clears it.

## Measurement behind ResumeStaleAfter

SELECT-only measurement at server time **2026-11-29 22:15:19 -07:00**, over the preceding seven days:
11 sessions with saves; all 11 also had consecutive-save gaps; 42 gaps; median 4070.5 seconds
(67.84 minutes); p90 52819.8 seconds (880.33 minutes); **36 of 42 gaps exceeded 15 minutes**.
Both endpoints of each gap were inside the window. Partitioning was by session, not module.
The constant comment records these figures; the threshold remains the brief's 15 minutes.

Measurement query:

```sql
WITH Saves AS (
 SELECT Session, WrittenAtUtc,
        LAG(WrittenAtUtc) OVER (PARTITION BY Session ORDER BY WrittenAtUtc, Id) AS PreviousAt
 FROM brain.LaneState
 WHERE Session IS NOT NULL
   AND WrittenBy NOT LIKE '% kor state TEST'
   AND WrittenBy NOT LIKE 'compaction %'
   AND WrittenAtUtc >= DATEADD(day,-7,SYSDATETIMEOFFSET())
), Gaps AS (
 SELECT Session, DATEDIFF(second,PreviousAt,WrittenAtUtc) AS Seconds
 FROM Saves WHERE PreviousAt IS NOT NULL
), Percentiles AS (
 SELECT PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY Seconds) OVER() AS MedianSeconds,
        PERCENTILE_CONT(0.9) WITHIN GROUP (ORDER BY Seconds) OVER() AS P90Seconds
 FROM Gaps
)
SELECT SYSDATETIMEOFFSET() AS MeasuredAt,
 (SELECT COUNT(DISTINCT Session) FROM Saves) AS SaveSessions,
 (SELECT COUNT(DISTINCT Session) FROM Gaps) AS GapSessions,
 (SELECT COUNT(*) FROM Gaps) AS Gaps,
 (SELECT COUNT(*) FROM Gaps WHERE Seconds > 900) AS Over15Minutes,
 (SELECT MAX(MedianSeconds) FROM Percentiles) AS MedianSeconds,
 (SELECT MAX(P90Seconds) FROM Percentiles) AS P90Seconds;
```

## Coverage, exclusions, and a same-class miss (office rule 11)

This checks that a save **happened**, never what was saved. An empty or week-old block re-saved
clears the reminder. A session whose turns never raise an ask—plain edits, no failed run, no commit—
is never told, however stale its resume. This is an opportunistic reminder, not periodic saving,
content validation, or a requirement that the session obey the reminder.

It covers session-owned saves from either writer, ignored test/compaction/other-session rows,
never-saved sessions with an old start, unchanged continuation limits, and preservation/logging
after the tested recoverable SQL error and timeout. A lost connection or transaction-destroying
error cannot guarantee a subsequent insert on that same transaction; those are outside the fault
proof above. A session killed before Stop is also outside this mechanism.

Subagent exclusion rests **only on SubagentStop not being wired**. HookInput cannot identify an
agent and no agent detection was added. `claude -p` is excluded from turn reasons only: a commit
ask can still carry this reminder, explicitly tested here.

One same-class fault it still misses: a session saves a resume for an unrelated module, then
continues work in the original module. The session-owned row clears the reminder even if the
current work is absent from that resume. The tests deliberately prove the specified session-wide
scope; they cannot establish semantic coverage of the saved text.

Replay has additional observational limits: wrapper commands and background saves may be missed;
a successful shell command need not prove a row with the right session was committed; the first
prompt may postdate the real session start; missing timestamps cannot establish age. These do not
affect the live database query.

## Process evidence

Goal: add the reminder to the existing ask. Done-when: requested behavior, targeted red/green proof,
timings, replays, and committed response. Budget: the brief's approximately 30-minute scope, narrowed
to the user's test allowlist; no full reruns, deployments, or production data writes.
One working session, no delegated agents, two completed filtered test runs, zero full-suite runs,
zero `testdiff` runs. One initial test-file compile error (the nested `Program.Options` name) was
caught and corrected before commit A. The new tests caught the 20 missing behaviors; no user
correction was needed. Token/dollar cost was not available. Final source review and `git diff --check`
found no whitespace errors or edits outside the requested implementation, tests, and response.

# Run owner response — 28 November 2026

Implemented items 1–3 and 5 by extending W8 in place. Item 4 is deferred under its conditional scope, as explained below.
Nothing is pushed, installed or enabled in settings. The coordinator still owns shipping and the held-back cases.

## Commits and scope

- A: `5f4adc7c` — `run owner A: cases (codex)`, tests alone, committed before implementation.
- B: `55bb341a` — `run owner B: record owners and promises in W8 (codex)`.
- This response is committed last, separately.

Worked only in `C:\VIsual Studio Projects\Operations-run-owner`, branch `run-owner`.
Initial HEAD was brief commit `65e39646`, immediately above `404f8d1a`; the guard was byte-identical to `404f8d1a`.
The existing `origin/develop` reference had advanced to `3b020e9f`; it was not reset or merged into this task.
No Framework worktree was created. No C# changed, and no .NET build, application suite or kor full suite was run.

Goal: make an existing W8 refusal identify the running session and its promise, and tell an active owner about an overrun.
Done when: failing cases committed first, hook behavior proved, real process reader exercised, response committed.
Budget: the brief explicitly leaves effort unbudgeted; the implementation scope remains the brief's.

## Evidence checked before implementation

Searched Operations `tools/`, `docs/codex/`, Framework `tools/`, and KOR.Drafter `db/tools/` for guard, run-owner,
commit-scope and query helpers. Reused W8, `DURATION_FIRST`, the fake-process seam, and Framework's existing refusal logger.
Read `CLAUDE.md`, `docs/HOW-WE-BUILD.md`, Framework `docs/BUILD-PLAN.md` (Two groups), and the relevant HANDOVER entries.

Read-only SQL verified row 1933's DoneWhen, including the omitted final words:
“red test first; reviewed, pushed, installed on Ian's go.” No database was written.
The cited W8 population is correct: 19 rows on 19–20 November, 18 judged right, zero judged wrong.
Settings inventory now finds 31 of 34 inspected immediate-child settings files wiring this guard, including all six
personal repositories. The brief's 27 was a historical count. Settings were not edited.

Read the actual local transcripts:

- `631f6ba9-1491-445b-b037-32a1f15eb03b`, L1216, `2026-11-06T20:09:58.708Z`: PowerShell, background true,
  timeout 600000, description `~12 min: rerun the full Core suite and the App PDF tests`.
- `1593c1cf-ae87-407e-8e29-18da700f8a1d`, L658/L665: the requested build. L668 is its refusal, not the call.
- L674 identifies testhost 25664, dotnet 32800 and vstest 34584, with local process starts around 13:10.
- L832 explicitly guessed the session from a window title. The new guard does not make that guess.

The owner call started in **KOR.Drafter**, but assigned `$op` to **Operations** and used `$op` in both project paths.
Existing `build_root` could not resolve this case. The replay relocates those paths into temporary trees and preserves
that assignment, the two projects, background flag, description and timeout. PDF-input preflight is stubbed for this
ownership replay; no historical drawings or real builds are run.

The brief's 13:10 / 13:22 are rounded local minutes. The exact hook time is 13:09:58.708 at the transcript's UTC−07
offset, with a promised end of 13:21:58.708. Hook messages report the corresponding exact UTC times, unambiguously.

## Implementation

`tools/claude_bash_guard.py`:

- `literal_build_paths` extends `build_root` for leading PowerShell assignments of literal absolute paths.
  It substitutes known values in double-quoted arguments; it never evaluates PowerShell or dynamic expressions.
- `processes` requests CIM `CreationDate`, explicitly serialized as UTC ISO text. `parse_procs` preserves it and
  still accepts old three-field fixtures. An unavailable snapshot is distinct from a successful empty snapshot.
- `busy_processes` extracts W8's existing process/own-project filtering. `busy_in` uses it and adds owner descriptions.
  The suite-copy exclusion, dotnet reuse-node exclusion, and KOR.Drafter test-slot reader remain.
- `run_promise` uses `DURATION_FIRST`: description first, otherwise positive timeout milliseconds / 60000,
  otherwise unknown. Ranges use their upper bound; seconds and hours convert to minutes.
- `run_targets` preserves project paths from the complete command even when the display command is truncated.
- `RunRecords` reads, matches, atomically writes and prunes the local records, formats ownership, and emits warnings.
- `main` writes a record only after all existing denial rules allow a classified Bash/PowerShell build/test/publish.
  It composes `additionalContext` with Rule 7's existing `updatedInput`; an overrun does not override another rule's denial.
- `deny(reason, matched=...)` keeps the existing logger. W8 puts `owner session <ids or unknown>` **before** the
  blocked command in Matched, so the logger's 400-character clipping does not immediately lose the owner.

This extends the existing Python build guard; it does not add a second W8, a background monitor, or a database store.

### Local record

One UUID-named JSON file per allowed run under `%LOCALAPPDATA%\KOR\runs\`:

| Field | Meaning |
|---|---|
| `version` | 1 |
| `session_id` | Hook session ID |
| `tree_root` | Normalized root from `build_root` |
| `start_folder` | Hook cwd at launch |
| `command` | First 300 characters |
| `started_at_utc` | UTC clock time, ISO format |
| `promised_minutes` | Numeric minutes or null |
| `promise_source` | `description`, `timeout`, or `unknown` |
| `background` | `run_in_background` boolean |
| `targets` | Absolute project paths used for command overlap |
| `observed_processes` | Observed PID/creation-time pairs |
| `last_warned_at_utc` | Last emitted overrun warning, or null |

Writes use a temporary file in the same directory followed by `os.replace`. Filesystem failures are silent.
Short-lived per-record lock directories serialize observation/warning updates, preventing a stale reader from erasing
another invocation's warning timestamp. An abandoned lock can be reclaimed after 30 minutes.

Records expire after 24 hours. A record whose process was observed is pruned when a successful snapshot no longer
matches it and none of its observed process identities remains. Unreadable creation times or command lines do not
prove completion. A record never observed running stays until expiry: a PreToolUse hook runs before process launch,
and another hook may subsequently refuse the call. A failed process query neither prunes nor warns.

Attribution requires the same tree, a process created no earlier than five seconds before the record, and overlap
with its project path. Multiple candidates remain unknown. Missing creation time remains unknown.
This is correlation, not cryptographic process ownership or an atomic build reservation.

### Denial and warning text

W8 retains its existing refusal prefix and adds this for each busy process:

```text
pid <pid> <name>: <process command>; owner session <session>; start folder <folder>;
ran <command>; started <UTC>; promised end <UTC> (passed / not yet passed)
```

The same-session suffix is exactly `it is your own run`. An unknown promise says `promised end unknown`.
Without a unique match:

```text
owner unknown (started before run records, or outside a guarded session)
```

On an allowed owner call, strictly after twice the promise, at most once per run per 30 minutes:

```text
your <command> started <t>, promised <n> min, has run <m> min and still holds <tree>;
other sessions are blocked: finish, stop it, or say why
```

Unknown promises never produce this warning. An idle session gets it on its next allowed shell call.

## Item 4: dirty checkout at first edit

Not implemented; no new hook/settings line was added and no second “mine” implementation was written.
The existing ownership implementation is Framework `tools/commit_scope_guard.py`, specifically `session_text` and
`unnamed`. Its hook accepts and is registered for Bash/PowerShell only. Operations' prior-art hook is registered for
Write, not Edit, and its implementation returns for other edit tools. `kor enforce` sees edits but has no call path
to those Python ownership functions. The API and sample-protection hooks also see edits; adding an unrelated ownership
guard to those would be a new responsibility, not an extension of the existing ownership guard.

The concrete coordinator follow-up is to extend **the existing commit-scope hook's matcher** to Write/Edit (and preferably
MultiEdit/NotebookEdit), then add its warning path in the same Framework module. Reuse `session_text`/`unnamed`, inspect
tracked and untracked dirt, keep first-edit state per session/tree, and attribute paths from local transcripts in the
matching project directory modified in the last 24 hours. Emit additionalContext only; never deny for dirt.
That requires a settings/hook change forbidden by this assignment. An alternative through `kor enforce` would need
an explicit Python-helper integration and its C# checks; neither that bridge nor a C# reimplementation was built.
Row 1933 should therefore not be closed as fully delivered by these commits.

## Red/green and validation

A's focused run against the unchanged `404f8d1a` implementation exited 1: **10 of 44 checks passed**, 34 failed.
Failures included missing records/owners/warnings and exceptions from the old reader's three-field unpacking.
A was never amended. During B, one fixture was corrected: its supposedly unobserved run had actually appeared in an
earlier two-tree process snapshot. The corrected test creates a genuinely unobserved run. B also adds boundary checks,
including stale readers, failed snapshots, missing metadata, non-build calls, CIM date parsing and long commands.

Final focused ownership checks: **46/46**. Final complete bash suite: **310/310**, exit 0.
The last added case first failed 45/46, proving that an unreadable command must preserve a known process identity;
the conservative pruning correction then passed in the final 310-case run.

Proofs ran sequentially: bash suite, remaining guard suites, real-process probe, then the final bash rerun after that
pruning correction. Scratch TEMP/TMP/LOCALAPPDATA were inside this worktree. Existing hard-coded main-checkout guard
paths in older suites were redirected in the test runner to this worktree, without changing those test files.

| Guard suite | Result |
|---|---:|
| bash | 310/310 |
| absence | 30/30 |
| api | 14/14 |
| asked | 15/15 |
| bash sample | 28/28 |
| grep sample | 16/16 |
| logging failure isolation | 21/21 |
| instrument | 19/19 decisions, 5/5 detections |
| look | 119/119 |
| prior art | 55/55 |
| run sample | 63 checks, 0 failures |
| SQL schema | 8/8 |

The first broad run used default modes: absence failed 11 checks and look failed 2 because the suites still expect
blocking from advisory/retired guards. Both guard/test pairs are unchanged from `404f8d1a`. Rerunning just those two
with their documented `KOR_GUARD_BLOCK=1` gave the results above. This is not a claim that the default broad run was green.
No production refusal-log insertion was tested; logger calls were captured in fixtures, and the existing failure-isolation
suite exercised its bad-host/raising-logger paths. `git diff --check` passed.

### One real-process check

Used an owned, hidden copy of Windows `cmd.exe` named `testhost.exe`, in a temporary project under this worktree.
It waited on stdin and executed **no build**. Submitted simulated hook inputs to the actual guard subprocess,
without `KOR_GUARD_PROCS`, using an isolated local record directory and no live logging marker.

CIM found PID **30804**, creation **2026-11-28T20:09:17.8492170Z**. The allowed hook wrote owner `run-owner-real-probe`,
start **20:09:16.344394Z**, promise one second. Another session's hook was denied with that owner and the passed
promised end **20:09:17.344394Z**. The owner's ordinary call produced additionalContext; its next call stayed quiet.
Releasing the probe's stdin let it exit normally; the next hook left **zero run records**.
No other session's process was started, killed or altered. This proves the production CIM reader and hook path,
not actual .NET build locking or two live Claude sessions; the coordinator retains that verification.

## Rule 11, limits and scorecard

Class: guarded builds lose their owner/promise between launch, refusal and later owner calls.
Covered: persisted fields, background flag, duration precedence/units/ranges, replay, own/unknown/ambiguous owners,
separate trees, full-command project matching, creation-time tolerance, twice-promise boundary, warning cadence,
Rule 7 composition, record pruning, unreadable metadata, I/O failure, and W8 Matched attribution.

Not covered: settings deployment, actual database inserts, other launch tools, arbitrary shell evaluation, explicit
solution-to-project expansion, or an atomic exclusion between simultaneous launches. W8's existing own-project
filter still limits what counts as busy. A multi-command call is represented by one root, as `build_root` specifies.
Process gaps between sequential commands can cause an observed record to be pruned; later ownership then reads unknown.
The local store is not a security boundary. Absent a completion hook, unmatched pre-launch records can remain for 24 hours.
Same-class fault still missed: a wrapper/tool outside the guard starts a build; W8 can see its process but has no owner.
An unguarded later run of the same project can also satisfy the correlation criteria while an old record remains.

Scorecard: one session, no sub-agents, zero real .NET builds, one bounded real-process probe, two complete bash-suite
runs during validation plus focused iterations, one broad guard pass and two targeted mode corrections. No push,
install, settings change, or database write. Tokens/dollar cost are not exposed here. No user intervention was needed.
Review finding: process absence before launch is not completion, and unreadable metadata is not absence. The harness
now carries those checks and isolates its local record storage, so ordinary test runs do not populate the live run store.

Automatic approval review rejected the native PowerShell recursive removal of this task's `.run-owner-checks`
scratch directory with “blocked by policy”, despite the command checking its resolved path against the worktree.
The scratch directory remains untracked; it contains test fixtures and validation logs. No cleanup workaround was attempted.

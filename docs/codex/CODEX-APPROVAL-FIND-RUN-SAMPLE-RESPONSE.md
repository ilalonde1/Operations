# Run-sample guard: approvals through kor

Implemented on `approval-find-1b` in `C:\VIsual Studio Projects\Operations-job1b`, starting at `0c3f5d5b`.
The guard now lifts a refusal only after `kor approval find` returns exit 0 and a valid success line for the payload's
session. Baseline: **63/63 passed**. Cases first: **70/100 passed, 30 failed** against unchanged production code.
After implementation: **100/100 passed**. No full test suite or .NET build/test was run.

| Commit | Content |
|---|---|
| `2c66685a` | A: cases only; red against the original guard |
| `c767f459` | B: implementation; the same 100 cases green |
| This response commit | Evidence, committed last |

Commits use plain `git commit`. The existing post-commit hook calls `kor capture-git`, which records the commit in
`brain.Event`. Ian explicitly authorized that normal hook on resumption; the no-database-write restriction applies to
the code/tests written for this task. Tests use a double and write no database rows. No hook was changed or bypassed,
and there was no push, installation, deployment, settings edit, database fixture insertion, or change to
`EphemeralReadScan.cs` or its tests. The only live approval query was the explicitly requested no-match check below.

Goal/done-when: replace this guard's transcript approval read with the verified kor contract, retain its write
protections, demonstrate red then green cases, and commit this response last. Scope: these two Python files and this
response. Prior art searched: `tools/` and `docs/codex/` for `approval find`, `brain.Event #`, and `KOR_EXE`, plus Framework
approval/capture code. The existing CLI and `ApprovalStore` supply the query and ingestion; no second recorder was added.

## Changes by file and line

| Location | Change |
|---|---|
| `tools/claude_run_sample_guard_test.py:3` | States coverage and limits; provenance/time filtering is represented by finder results, not retested against SQL. |
| `tools/claude_run_sample_guard_test.py:22` | Counts executed cases; the final summary at line 210 prints passed/total/failed. |
| `tools/claude_run_sample_guard_test.py:85` | Runs the real guard as `__main__` in a child Python process via `runpy`, with only the subprocess transport and refusal logger doubled. |
| `tools/claude_run_sample_guard_test.py:114` | Supplies stdin and controlled environment; records the finder argv, session environment, timeout and launch options. No transcript lift fixtures remain. |
| `tools/claude_run_sample_guard_test.py:144` | Migrates the existing main cases to finder results, including the deliberately changed four-prompts-ago expectation. |
| `tools/claude_run_sample_guard_test.py:160` | Checks exact arguments, environment propagation/replacement, 12 hours, 20 seconds, executable override/default, and preservation of unrelated environment values. |
| `tools/claude_run_sample_guard_test.py:176` | Exercises finder failures, malformed output, session validation boundaries, and calls that must never run the finder. |
| `tools/claude_run_sample_guard_test.py:204` | Exercises the production stdout parser with a success-line fixture and `no typed approval`, plus clipped display text without the token. |
| `tools/claude_run_sample_guard.py:23` | Documents the wider 12-hour policy and why the old last-three rule cannot be retained through this store. Lines 34 and 45 state capture/forgery limits and fail-closed lookup behavior. |
| `tools/claude_run_sample_guard.py:111` | Parses one `brain.Event #<positive id> <DateTimeOffset O-format> <session>: <text>` line, validates the timestamp and exact session, and rejects extra output. |
| `tools/claude_run_sample_guard.py:125` | Replaces `ian_typed`/`LOOKBACK` with `approved(payload)`: validate session, invoke kor, require exit 0 plus a parsed line, and deny on launch/timeout/process errors. |
| `tools/claude_run_sample_guard.py:164` | Keeps transcript-write denial and corrects its explanation: it protects the record kor ingests. |
| `tools/claude_run_sample_guard.py:244` | Passes the payload to the new approval check only after `decide()` finds a refusal. |

The invoked argv is:

```text
<KOR_EXE, or C:/KOR-Operations/kor/kor.exe> approval find --pattern IAN-APPROVED-SKIP-SAMPLE --since-hours 12 --session <payload session_id>
```

The child environment preserves existing variables and sets `CLAUDE_CODE_SESSION_ID` to that same payload session.
Invocation uses an argument list, no shell, closed stdin, captured output, and a 20-second timeout. A missing, nonstring,
empty, longer-than-64-character, non-ASCII/invalid-character, or literal `unknown` session denies without invoking kor.
Allowed tool calls never invoke it. Missing executables, database failures, nonzero exits, timeouts and malformed
success output cannot lift the refusal.

## Verified contract and capture timing

`Kor.Operations.Framework.Cli/Program.Approval.cs:16` rejects invalid/unknown sessions; lines 20, 22 and 23 call the store
and implement the documented no-match/success output. The success timestamp uses `DateTimeOffset` format `O`, including
seven fractional digits and an offset. The displayed text is clipped to 300 characters, so the parser intentionally
does not demand the token in that excerpt: kor already matched the stored text.

`Kor.Operations.Framework/Capture/ApprovalStore.cs:283` defaults the ingestion session from `BrainStore.CurrentSession()`
and ingests it before the query at line 284. `Capture/BrainEvents.cs:82` reads `CLAUDE_CODE_SESSION_ID`; `--session` does
not set it. `Enforce/SessionRoles.cs:16` accepts exactly 1–64 ASCII letters/digits/underscores/hyphens. The Python check
mirrors that rule and the CLI's extra `unknown` rejection.

The 12-hour rule is **wider with respect to prompt count** than the previous last-three-prompts rule. Although events
have timestamps and transcript line metadata, `ApprovalStore.cs:160` records only token-bearing prompts. Its ordering
at line 294 orders those recorded approvals, not all typed prompts. It therefore cannot supply the last three typed
prompts without another source/read. The requested window also expires approvals after 12 hours, which the old prompt
count alone did not do. A token four prompts ago can now lift when the finder matches it within the window.

**No: the checked-in kor capture hook does not already ingest typed prompts at `UserPromptSubmit`.**
`.claude/settings.json:416` has the prompt recorder, plan check, signin status, context and recall hooks there.
`capture-tool` is registered for Bash/PowerShell at `PostToolUse` (line 487) and `PostToolUseFailure` (line 499).
`Kor.Operations.Framework.Cli/Program.cs:391` performs ingestion in `CaptureTool`; `ApprovalStore.Find` also ingests
before querying. Thus the explicit environment handoff lets this lookup ingest a just-typed approval before the next
post-tool capture. This conclusion concerns the inspected repository configuration and code, not uninspected user
settings or other machines. No hook installation was changed.

## Red/green evidence

Command at each stage:

```powershell
python -I tools/claude_run_sample_guard_test.py
```

Before any edit, the original run produced 63 `ok` lines, `RUN SAMPLE GUARD TEST PASS: 0 failed`, exit 0. The case count
was recorded before changes. A second baseline run counted the output with this PowerShell wrapper:

```powershell
$result = @(python -I tools/claude_run_sample_guard_test.py)
$testExit = $LASTEXITCODE
$result
'BASELINE: {0} cases, {1} failures, exit {2}' -f @($result | Where-Object { $_ -match '^(ok   |FAIL )' }).Count, @($result | Where-Object { $_ -match '^FAIL ' }).Count, $testExit
exit $testExit
```

Result: `BASELINE: 63 cases, 0 failures, exit 0`.

| Stage | Cases | Passed | Failed | Exit / summary |
|---|---:|---:|---:|---|
| Original code and tests, before edits | 63 | 63 | 0 | 0; `RUN SAMPLE GUARD TEST PASS: 0 failed` |
| A, expanded cases with unchanged guard | 100 | 70 | 30 | 1; `RUN SAMPLE GUARD TEST FAIL: 70/100 passed; 30 failed` |
| B, identical cases with changed guard | 100 | 100 | 0 | 0; `RUN SAMPLE GUARD TEST PASS: 100/100 passed; 0 failed` |

The A run preceded its commit and any production edit. No A case was amended after that red run. All 53 existing
`decide()` file/command cases remain unchanged. All ten existing main scenarios remain represented through the double;
the obsolete four-prompts-ago denial intentionally becomes a within-12-hours allowance. There are 37 additional cases.

| Cases | Count | A passed / total | B passed / total |
|---|---:|---:|---:|
| Existing file decisions, including transcript-write protection | 20 | 20/20 | 20/20 |
| Existing denied commands | 20 | 20/20 | 20/20 |
| Existing allowed commands | 13 | 13/13 | 13/13 |
| No transcript / finder finds nothing | 1 | 0/1 | 1/1 |
| Typed and queued approvals | 2 | 0/2 | 2/2 |
| Lane brief, peer message, tool result, assistant text: finder returns no match | 4 | 0/4 | 4/4 |
| Four prompts ago, within 12 hours: finder matches | 1 | 0/1 | 1/1 |
| Existing allowed main call and invalid JSON; neither queries | 2 | 2/2 | 2/2 |
| Exact argv/environment/timeout/default executable contract | 6 | 0/6 | 6/6 |
| Expired approval: finder returns no match | 1 | 0/1 | 1/1 |
| Missing exe, timeout, DB error, nonzero-with-success-line, malformed/no-match/empty/wrong-session/bad-date/extra-line stdout | 10 | 0/10 | 10/10 |
| Invalid sessions deny without querying | 12 | 12/12 | 12/12 |
| Valid session boundaries | 3 | 0/3 | 3/3 |
| Read, unrelated Edit, read-only PowerShell never query | 3 | 3/3 | 3/3 |
| Production stdout parser, including clipped text | 2 | 0/2 | 2/2 |
| **Total** | **100** | **70/100** | **100/100** |

Several negative cases were already denied in A, but correctly failed the new assertion that a valid-session refusal
must consult the finder. Their red result does not imply the original guard granted those requests.

The success-line stdout fixture supplied by the subprocess double is:

```text
brain.Event #12345 2026-12-02T04:43:15.5621590+00:00 12345678-1234-1234-1234-123456789abc: IAN-APPROVED-SKIP-SAMPLE fix the stop
```

This is a synthetic fixture matching the verified CLI format, not a claimed live approval row. The production parser
handles it both through main and directly, and rejects `no typed approval`. Finder failure cases inject
`FileNotFoundError`/`TimeoutExpired` or completed-process results; they assert the real `timeout=20` argument but do not
wait 20 seconds or claim to test operating-system process termination.

## Source-removal and live no-match proof

```powershell
rg -n "transcript_path|ian_typed|LOOKBACK" tools/claude_run_sample_guard.py
```

Result: **no output, exit 1 (zero matches)**. No hit remains to explain. The `.claude/projects/**/*.jsonl` write
protections remain; they inspect target paths and do not read transcripts. `git diff --check` and
`git diff 0c3f5d5b --check` produced no output and exited 0.

The live contract was run **once**, against the existing installed executable:

```text
C:/KOR-Operations/kor/kor.exe approval find --pattern IAN-APPROVED-SKIP-SAMPLE --since-hours 12 --session 00000000-0000-0000-0000-000000000000
```

It was launched through Python `subprocess.run` with `CLAUDE_CODE_SESSION_ID` removed from that child environment,
closed stdin and timeout 20. With no calling session, `Transcript()` returns null and `Ingest()` returns before writes
(`ApprovalStore.cs:321` and line 53); the explicit query session is still the all-zero ID. Captured result:

```text
stdout: 'no typed approval\n'
stderr: ''
exit: 1
```

This proves only the installed CLI's no-match path against the real database. **It does not prove that a real typed
approval is ingested or found.** No positive approval was inserted or fetched for this task.

## Limits

- The tests prove this guard's decision and subprocess contract using finder results. They do not independently
  validate kor's SQL filtering, provenance detection, ingestion timing, quote/fence rules or time arithmetic.
- The guard reads the decision through kor; kor still ingests transcripts. Missing capture enrollment can leave a
  prompt unrecorded until that session's approval lookup/capture runs. No new `UserPromptSubmit` capture is installed.
- An `ian-typed` row forged by a holder of `korbrain_app` INSERT rights can grant. The configured executable is trusted;
  this is not an authentication boundary or a sandbox.
- Existing misses remain: indirect/scripted writes, alternate wrappers or Revit paths, and other omissions described
  in the guard header. The protections against direct transcript writes are unchanged.
- This does not implement the parallel Drafter job, update the deferred ephemeral-read allowlist, install the guard,
  or claim completion of all work on row 2092.

Process: two baseline runs, one red run, one green run of this focused Python script; one live no-match query; no full
suite, .NET build, delegated agent, push or install. Checks caught the expected missing finder/parser behavior. Final
review checked the argument/environment distinction, prompt-count policy change, retained write protections and
scope. The task changes exactly the two requested Python files and this response.

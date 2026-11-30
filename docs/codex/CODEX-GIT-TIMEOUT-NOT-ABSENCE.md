# CODEX-GIT-TIMEOUT-NOT-ABSENCE - a git that times out or fails is "could not check", never "not tracked"

Worktree: `C:\VIsual Studio Projects\Operations-git-timeout`, branch `git-timeout` at Operations develop 07c8c6cf.
Work ONLY in this worktree. Commit there normally (the installed git hooks' own capture writes are allowed); do not
push, do not install anything, do not change settings or hooks, do not write any database yourself (the tests' own
rolled-back writes are allowed). **Do not run the full test suite** - the coordinator runs it alone afterwards; run
the test classes you touch by `--filter`. About 45 minutes.

## Why (board row 1521; item 9 of Ian's 15 issues - a false ABSENCE claim)
3 Nov: on Operations da96c579 the full kor suite failed `K4Tests.LiveAGitSourceCarriesCommitPathAndBlob`,
`LiveTheSameNameSupersedes` and `StartLiveTests.LiveSeededRecordsShowAndSupersededOrResolvedDoNot` with
"docs/KNOWLEDGE-IDE.md is not tracked at 58966d2594 in Framework" while the file IS tracked (`git rev-parse` 0.135 s
later). Under load a git call ran past its 5 s timeout, `Git.Run` returned null, and the caller read null as "not
tracked". The same happens live: `kor record` can refuse, or mark stale, a record whose source file exists. Everything
Ian catches is a claim about absence; a timeout must never become one.

## What exists (verify every line)
- `Kor.Operations.Framework/Capture/Git.cs`: `Run(dir, args)` (line 14) and `Run(dir, timeout, args)` (23-24) return
  `Stdout` only when `Exec(...).Ok`, else null - so a timeout, a failure to start, and a clean non-zero exit ("no such
  path") all read as null. `Exec` (33+) already returns `Result(ExitCode, Stdout, Expired)` (lines 18-21; row 2206).
- `Kor.Operations.Framework/Records/RecordStore.cs`: `At` (75-83) throws "'<rev>' is not a commit" or "<path> is not
  tracked at <sha>" on a null; `BlobAt` (106-111) returns null for both "not a file there" and "git did not answer";
  `Verify` (117-131) throws "is not a commit" / "is not tracked" the same way. Those messages are ABSENCE claims.
- 33 `Git.Run(` call sites in Kor.Operations.Framework and .Cli (`rg -n "Git\.Run\(" --glob "*.cs"`).
- `Kor.Operations.Framework.Tests/K4Tests.cs:205-216` (`LiveAGitSourceCarriesCommitPathAndBlob`) records a source at
  the LIVE Framework HEAD while other sessions commit there - the second cause the row's evidence names.

## The change
1. In `RecordStore` (`At`, `BlobAt`, `Verify`) use `Git.Exec` so the three outcomes are told apart: git answered
   "no" (exit 1/128 with no expiry, e.g. `rev-parse --verify --quiet` printing nothing) -> the existing absence
   message; git expired, could not start, or failed in another way -> a NEW refusal "could not check <path> at <sha>
   in <repo>: git timed out after N s / failed (exit X) - nothing is claimed about the file; run it again". Keep the
   refusal type (`RecordRefusedException`) so callers behave as now, but the message must not say "not tracked" or
   "is not a commit". `BlobAt`'s callers that only need a yes/no must get the three-way answer (a small result type or
   a `bool? / Unknown` is fine - say which and why).
2. Audit the other `Git.Run` callers once: list every one whose null branch WRITES or PRINTS an absence or staleness
   claim (not tracked, missing, stale, no such commit, not found) - fix those the same way; leave callers whose null
   only means "skip, record what you can" (the capture hooks, Git.cs's own summary) and say so. Give the list in the
   response as X of 33 changed, with one line per changed caller.
3. `K4Tests.LiveAGitSourceCarriesCommitPathAndBlob`: stop depending on the LIVE Framework HEAD moving under it - cite
   a fixed commit the test reads once at its start (or a temp repo, as `LiveAnUntrackedOrDirtyFileIsRefused` already
   does with `TempRepo.Create()`), so another session's commit mid-test cannot fail it.
4. Header (office rule 11) on `Git.Run`/`RecordStore`: what is covered, what is not, one same-class fault still missed.

## Cases first (commit A, red at base), then the change (B), then the response (C)
- A forced git timeout (a timeout of 1 ms, or a `git` that cannot start - e.g. a working directory that does not
  exist) on `At`, `BlobAt` and `Verify`: no message contains "not tracked" or "is not a commit"; it says "could not
  check".
- A real absent path in a temp repo: still "not tracked" (the good refusal is kept).
- A real present path: the source is returned as now.
- Each changed caller from point 2: one case of its timeout branch.
Red at base means: the timeout cases FAIL on 07c8c6cf (quote the failing message - it should be the false "not tracked").

## Proof and hand-back
- The filtered classes you touch (at least `K4Tests`, the RecordStore tests, and every class of a changed caller):
  totals before and after; every build/test command you pipe sets `set -o pipefail` or is not piped; the new message
  literal found in the built DLL (UTF-16, `tools/verify_built_strings.py`).
- `git diff --stat 07c8c6cf..HEAD`.
- Hand back `docs/codex/CODEX-GIT-TIMEOUT-NOT-ABSENCE-RESPONSE.md`: commits; red-then-green per case; the caller list
  (X of 33 changed); the header text; what it covers and does NOT cover (start from: a git that answers WRONGLY but in
  time is still believed).

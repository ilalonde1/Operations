# CODEX-DIRTY-CHECKOUT-WARN - warn a session at its first edit of a checkout another session has left dirty

Written 28 Nov 2026 by the Framework coordinator (session 5151ee2a). Ian 28 Nov, "1 yes" (record #140939): extend the
EXISTING commit-scope hook to Write/Edit. This is board row 1933's last item (4); items 1-3 and 5 shipped today (Operations
develop b3f9f353). Your own round-1 run-owner response named the route - read `docs/codex/CODEX-RUN-OWNER-RESPONSE.md`
section "Item 4" first.

GOAL: a session that edits a file in a checkout where ANOTHER session has uncommitted changes is told so at its first edit
there, with who and which files. DONE WHEN: cases red first and committed alone; the change; the guard's test file green;
the response written. BUDGET: one Codex session, effort unbounded (Ian 23 Nov); Python only; reads the files named here.

Where: Framework `tools/commit_scope_guard.py` (277 lines; `session_text` :156, `unnamed` :185, `hook` :238 - today it
returns at :243 for any tool but Bash/PowerShell) and its test file beside it. Work ONLY in the worktree
`C:\VIsual Studio Projects\Framework-dirty-checkout-warn` (branch dirty-checkout-warn, from fs01 main 50d62bd). EXTEND this
guard; no new guard, no new file except tests.

1. `hook` accepts Write, Edit, MultiEdit and NotebookEdit (their `file_path` / `notebook_path`) besides Bash/PowerShell. For
   those edit tools it NEVER denies: it returns `additionalContext` only. Bash/PowerShell behaviour is unchanged (a case proves
   the commit-scope refusals are byte-identical on today's test inputs).
2. The warning fires on the session's FIRST edit inside a given git top-level (per session + top-level; keep that state in a
   small local file under %LOCALAPPDATA%\KOR, as run-owner does - atomic write, pruned after 24 h), when that checkout has
   tracked-modified or untracked files that THIS session did not write (reuse `session_text` / `unnamed` - the same
   attribution the commit refusal uses, including the subagent-transcript reading of record #133689). It names the files (up
   to 10, then "+N more") and, where the transcripts of the last 24 h in the matching project folder show which session wrote
   them, that session's id; else "owner unknown". A checkout that is clean, or dirty only with this session's own files, is
   silent. A second edit in the same checkout is silent.
3. Cost: the warning path runs at most one `git status --porcelain` per first edit; every later edit in that checkout does
   no git call. Measure: median hook time of an Edit call, first and later, on a real worktree.
4. Cases (red first): first edit in a checkout with another session's modified file -> one warning naming it; second edit
   silent; own-files-only silent; clean silent; a file outside any repo silent; a subagent's edit attributes the parent's
   files as its own session's (record #133689); Bash commit refusals unchanged.
5. Settings: write NOTHING to any settings file. In the response give the exact settings change (the matcher line and where)
   for the 6 repos that wire this guard today (Framework, Operations, KOR.Drafter, NetworkOps, KOR.RevitTools, KOR
   Inspections Bookings) - the coordinator applies it after checking.
Limits: no push, install, settings or hook change, database write; commit in the worktree only. Response
`CODEX-DIRTY-CHECKOUT-WARN-RESPONSE.md` beside this brief in the worktree's repo is not possible (this brief is in
Operations), so write the response as `docs/codex/CODEX-DIRTY-CHECKOUT-WARN-RESPONSE.md` in the Framework worktree and commit
it there. State what it does not cover and one same-class miss. The coordinator holds back real moments for the check.

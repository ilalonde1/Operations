# CODEX approvals from the DB 2: capture-tool pays nothing when no new approval can be in the transcript (the ONE fix round)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework Worker, session 84f370fd, 1 Dec 2026). Every statement below is a claim; check it.

## Why (second reader, 1 Dec 21:1x, measured)
Round 1 (CODEX-APPROVALS-FROM-DB.md; 41483a7a..a857f977) passes: full suite alone at a857f977 2510 passed / 3 failed of 2513,
`kor testdiff` vs obj/approvals/approvals-base.trx NO NEW FAILURES (the 3 are base failures, 41 new tests, 0 failing). But
`kor capture-tool --hook` (PostToolUse, EVERY tool call in every session) got slower. Like for like - both built with
`dotnet publish -c Release -r win-x64 --self-contained false`, base = 3f935f77 (same product code as 09f31815), interleaved 30
runs each, a benign Read PostToolUse payload on a real, UNCHANGED transcript: base median 95.6 ms / p90 111.6 ms, new median
139.5 ms / p90 167.3 ms (+44 ms / +56 ms). On an unchanged transcript `ApprovalStore.Ingest` (Capture/ApprovalStore.cs:31-43)
should return before reading anything, so the cost is somewhere else on that path (assembly/static init, CheckCache.LoadRole,
TailHash, the call site Program.cs:388, or something else) - find it by measuring, do not guess.
`kor enforce` on a benign PreToolUse measured no added cost against the installed kor (new median 116.8 vs 137.3 ms); confirm it
like for like as well.

## Build
1. Find where the +44 ms goes (measure each step; say the numbers).
2. Make capture-tool's added cost on an unchanged transcript, and on a transcript that grew by lines with no
   `IAN-APPROVED-` text, not measurable: median within 5 ms of base, like for like as above, 30 interleaved runs. A cheap
   pre-check is allowed (e.g. skip the whole ingest unless the appended bytes contain `IAN-APPROVED-`), but the approval
   behaviour and every round-1 case must stay exactly as they are.
   NOTE: on an UNCHANGED transcript Ingest returns at :43 before reading, so the +44 ms there is BEFORE :43 or at the call
   site (LoadRole, GetFullPath/FileInfo, ApprovalStore/ApprovalPrompt static Regex init, JIT) - find that first. In a LIVE
   session the transcript grows before nearly every PostToolUse, so the GROWN path (every appended line through JsonDocument.Parse,
   :58) is the real hot path: the pre-check is for that. A skip must still count newlines, keep the unfinished-last-line handling
   (:61-72, :90-100) and save the new Scan (Length, Line, TailHash) - case: a block without a token, then one with, and the
   recorded line equals a full scan's. Byte-search a whole span (a token split across chunks must not be missed), and state the
   assumption that the transcript never escapes `IAN-APPROVED-` as \uXXXX. The readers (`Find`, BudgetApproval.cs:24,
   CoordinatorApproval.cs:24) share this path: the WITH-token case goes through Find too.
3. Keep every round-1 guarantee: a typed token is in brain.Event before the reader decides; lane briefs and peer messages
   never recorded; idempotent on uuid; DB errors deny.

## How
Same worktree and branch (`approvals-from-db`, at a857f977). Cases first only if behaviour changes (it should not): add a case
proving an appended block WITHOUT a token does no DB call and no full scan, and one WITH a token still records. Commit with
PLAIN `git commit`; never write-tree/commit-tree/update-ref, `--no-verify` or `-c core.hooksPath` (record #146349). Run the
ApprovalStore*, Budget*, CoordinatorRole* tests by filter before and after; do NOT run the full suite (the second reader does).
No push, no install. Append a "Round 2" section to `docs/codex/CODEX-APPROVALS-FROM-DB-RESPONSE.md` with the measured step
costs and the before/after medians.

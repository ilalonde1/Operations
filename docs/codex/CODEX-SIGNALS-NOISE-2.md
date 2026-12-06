# CODEX Signals noise 2: the plan review's three points (board row 9664)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Operations lead, session 217fc379, 6 Dec 2026). Every statement below is a claim; check it.

## Why
Round 1 (CODEX-SIGNALS-NOISE.md, uncommitted in this worktree) works. The board row's plan review asked three things round 1 did not do:
1. signals-cleanup must dismiss through the existing DismissOpportunitySql / RestoreOpportunitySql in Kor.Opportunities.Data/MajorProjects/SqlPursuitLifecycleStore.cs (:221-264, find them) so the audit log and its guards apply and 'reversible' means the same as an Ian dismiss/restore; SqlSignalsCleanupStore.cs:27 writes its own UPDATE. Reuse that SQL (or the store method) with DismissedBy 'signals-cleanup' and the rule as the reason; keep the dry run, RowVersion/latest-observation checks and exit codes.
2. A dismissed row must stay dismissed when the feed re-sends the same item: show where ingestion refreshes an existing row (IngestionService) and that it never clears DismissedAtUtc; add a test.
3. Say whether NewsFeedPollService / NewsMentionClassifier (Kor.Opportunities.Data/Awards, registered in Worker Program.cs) is the path BC Gov news takes into Opportunities; if it is, apply the same rule there; if it uses an LLM, say so and do not change it (Ian decides).

## How
Same worktree and branch (signals-noise), do not commit. Run unpiped: dotnet test Kor.Opportunities.Data.Tests; dotnet build Kor.Opportunities.Worker. Append a 'Round 2' section to docs/codex/CODEX-SIGNALS-NOISE-RESPONSE.md with file:line for each point and the test counts. Claim nothing you did not run.

# CODEX Signals noise 3: the Signals tab hides Won and Lost rows (board row 9664)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Operations lead, session 217fc379, 6 Dec 2026). Every statement below is a claim; check it.

## Why (measured 6 Dec 13:4x on live)
Rounds 1-2 are pushed (40c3b96c) and live; signals-cleanup --apply dismissed 43 rows (36 BdAlertsMailbox, 7 BCGovNewsRss with Status New). 74 more BCGovNewsRss rows are undismissed with Status 7 (Lost), set by DataRetirementJob (UpdatedBy), and they still show in Opportunities > Signals because OpportunityHubSelection.Matches (Signals: Kind Application or Other) never looks at Status and the list's StatusFilter defaults to null (OpportunitiesViewModel.cs:378/1107). A lead list of new signals has no business showing retired or lost rows.

## Build
1. Signals shows only open leads: OpportunityHubSelection (and the Grab list if it uses the same predicate) excludes Status Won and Lost in the Signals segment. Bids keeps its current behaviour; Mine keeps showing the user's own rows whatever their status. If the user explicitly picks Won or Lost in the Status filter, show them (an explicit choice wins).
2. Tests: Signals hides a Lost and a Won row of kind Other and Application; Mine still shows the user's Lost row; an explicit Status=Lost filter shows it.

## How
Same worktree, branch signals-noise at 40c3b96c, do not commit. Close nothing you did not open. Run unpiped: the App tests with filter FullyQualifiedName~OpportunityHub|FullyQualifiedName~Dcc|FullyQualifiedName~Bazaar|FullyQualifiedName~BdScreensRender; dotnet build Kor.Operations.App. No database, push or deploy. Append 'Round 3' to docs/codex/CODEX-SIGNALS-NOISE-RESPONSE.md with file:line and counts. Claim nothing you did not run.

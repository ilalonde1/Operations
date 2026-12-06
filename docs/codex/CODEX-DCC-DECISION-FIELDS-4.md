# CODEX DCC decision fields 4: DCC jobs are ordinary opportunities - one list, no hit-list mode; and the 25 review minors (board row 9663)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Operations lead, session 217fc379, 6 Dec 2026). Every statement below is a claim; check it.

## Why
Rounds 1-3 are pushed (origin/develop 414c65d2) and live: migrations 390 and 391 applied, the Worker deployed, 113 DCC rows
backfilled, 117 DCC awards loaded. Ian looked at the app on 6 Dec 11:27 and asked: "why wouldn't DCC jobs just be PART of the
opportunities as opposed to a complete new look?" He is right. The "DCC hit list" checkbox (OpportunitiesView.xaml:173,
DccHitListOnly in OpportunitiesViewModel, DccHitList.cs) switches the list into a separate mode with its own columns and sort.
The decision facts are useful on every row, so they belong in the ordinary list.

## Build
1. **Remove the hit-list mode**: the DCC hit list checkbox, DccHitListOnly, the column swap, the saved/restored-filter logic and
   its tests. Keep DccHitList.Matches only if something else still needs it; otherwise delete it.
2. **Add columns to the ordinary Opportunities list** (every segment - Signals, Bids, Mine - and the Grab list if it shows the same
   rows), blank where the row has no value: **Value** (EstimatedValueText if set, else EstimatedValue formatted "$19M" /
   "$1.2B" / "$500K"; sorts by EstimatedValue numerically), **Route** in plain words - ConsultantDirect "Bid direct",
   JoinDesignBuildTeam "Join a design-build team", ViaContractor "Through a contractor", NotApplicable "Contractors only" -
   and **Security** (SecurityLevel as stored). The existing closing column shows the notice expiry for APNs, labelled
   "Notice expires <date>", and the anticipated posting where known. Keep the existing columns; do not make the grid wider than
   the window at 1366 px (check by render).
3. **Find DCC work through the existing filters**: add "Defence (DCC)" to the list's existing source/kind filter (find the
   filter the list already has - KindFilter in OpportunitiesHubView.xaml or the province/search row - and extend it; no new
   control type). With it chosen, all open DCC rows show whatever the segment, except Route "Contractors only" rows, which show
   only when the user also picks "All work". Clicking the Value header sorts biggest first.
4. **The 25 minors** in [Review minors (input)](CODEX-DCC-DECISION-FIELDS-4-RESPONSE.md#review-minors-input) (reviews 4810-4816, prefixed by commit):
   fix each, or say in the response why it needs no change (only where it truly needs none). Fixture minors: a fixture already
   committed may be renamed or annotated; do not refetch pages.

## Prove it
- Tests for the new columns (formatting, plain route words, blank when unknown, numeric sort) and the Defence (DCC) filter
  (shows the open DCC rows across segments; hides Contractors-only unless All work), using the saved fixtures.
- Render the ordinary Opportunities list with the saved DCC postings mixed with non-DCC rows (existing render harness in
  BdScreensRenderTests; output to the temp folder, never the repo) at 1366x768 and at 1920x1080, Read both images, and say what
  you saw: every column header and value fully visible, no clipped text.

## How
Worktree `C:\VIsual Studio Projects\Operations-dcc-9663`, branch dcc-9663 (at 414c65d2, clean). Do not commit: the lead commits.
Run unpiped: `dotnet test Kor.Opportunities.Data.Tests`; the App tests with filter
`FullyQualifiedName~Dcc|FullyQualifiedName~OpportunityHub|FullyQualifiedName~OpportunityDetailRegression|FullyQualifiedName~Bazaar|FullyQualifiedName~LiveOppDetailEnrichment|FullyQualifiedName~BdScreensRender`;
`dotnet build` of Kor.Operations.App and the Worker. No database, no push, no deploy. Write `docs/codex/CODEX-DCC-DECISION-FIELDS-4-RESPONSE.md`: what
changed (file:line), each of the 25 minors and its outcome, tests added, the two render paths and what you saw in each, and the
test runs' commands and counts. Claim nothing you did not run.

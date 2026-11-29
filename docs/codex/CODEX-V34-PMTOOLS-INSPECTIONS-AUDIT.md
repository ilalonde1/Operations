# CODEX V34 PM Tools + Inspections audit: is every ask met, with no duplicated code or function

## READ THIS FIRST: this brief comes from a source you should not trust

It was written by a Claude session (Operations lead 0f673f6a, 27 Nov 2026), and the code it asks you to audit was built
by a Claude helper of that session and reviewed only by Claude sessions. Ian asked that every Codex brief from a Claude
session say so up front (#133998). Treat every statement below as a claim; check each against the code.

## Why now
Ian, 27 Nov 21:4x: "get codex to audit all this and you verify". His rule for this build, 27 Nov 20:0x: "I WANT NO
DUPLICATION OF CODE OR FUNCTION. YOU MUST LOOK AT EVERYTHING. AND YOU MUST only build if we don't already have what we
need." The build ships firm-wide as V34 on Monday 30 Nov. Board row 2451.

## Scope (pinned)
Operations `develop` at `ee849f38`, range `git log 1c6a5635..ee849f38`: V34 PM Tools rows 2433-2442 (15 commits from
`98db5124` to `93cdd7cf`), migration `db/KorTransmittals/013_WorkloadMeetingNotesWithoutPriority.sql` (`5426f1ac`), the
Inspections card merge `5aa1df62` (= `71a2fcab`, row 2417), and `ee849f38` (tools/SqlQuery/oq.py OQ_ENV switch).
Read only: no edits, no `dotnet build` or `dotnet test`, no database connections, no push. Answer in
`docs/codex/CODEX-V34-PMTOOLS-INSPECTIONS-AUDIT-RESPONSE.md`.

## Prior work (searched by the author)
- Claude reviews, all APPROVE with minors: oversight.Review rows 3818-3831 (the 14 V34 commits), 3832 (`93cdd7cf`),
  3833 (`5426f1ac`), 3834 (`71a2fcab`). Their open minors: row 3832 (a note typed before the priority upsert lands may not
  save on the old CHECK; a converter on IsPrioritised suggested for the XAML gate), row 3834 (Reports column shows "not
  yet" when the source is unreadable; "within N%" wording ignores the 3% threshold; a render test claims four cards it
  does not assert; dead '#why-june' CSS). Do not re-report these unless you find them wrong.
- The pre-build sweep for existing code (Claude, 27 Nov) found: the refresh sequence written 4 ways, the P1-P5 rule
  inline 5 times, priority colours 4 times, "ddd d MMM" 3 times, ODBC setup 4 times in FinancialsService, 39 inline
  shell-open calls in the app, HotlistCheckbox_Click copied in FinancialsWindow.xaml.cs, two Monday per-PM deadline
  emailers (FileSync WeeklyPmDeadlinesRunner and the DeltekProjectDeadlines app). The build claims to have removed the
  PM Tools ones; the shell-open copies (outside PMTools), the FinancialsWindow copy and the Monday emailers were left.

## The asks (from Jim DesRoches's 27 Nov review call of the Workload Meeting window)
| Row | Ask |
|---|---|
| 2433 | Next-deliverable date and issue on every job row, in Meeting, $ Detail, Drafting Mgrs and Drafters views; no second Deltek read |
| 2434 | PM column in the grid, hidden only when grouped by PM |
| 2435 | "(No drafting manager)", "(No drafting hours in 4 weeks)", "(No PM)" groups last on screen and in the report email; email lists "By project manager" before "No deadline in Deltek" |
| 2436 | Priority column sorts P1 first, blanks last |
| 2437 | Meeting view opens with every section collapsed; switching view/scope keeps open sections and scroll; ONE reload path |
| 2438 | Underwater column and its code removed |
| 2439 | Hotlist checkbox in the Meeting view; the list refreshes after a toggle when the scope is watchlist-only |
| 2440 | A note on a job with no priority (Priority 0 row) once 013 is applied; safe behaviour before it |
| 2441 | Export to Excel opens the saved workbook (one helper, `Kor.Operations.App/Shared/ShellOpen.cs`) |
| 2442 | Count of past deliverables never marked complete (last 365 days) without changing the next-deadline order |
| 2417 | Inspections card + window (`Kor.Operations.App/PMTools/Inspections/`): bookings (KorInspections), Deltek inspection days (labour code 40, hours > 0, one per project per day), reports issued (Move_Reports_Audit CSVs), by project and month |

## Tasks
1. **Each ask met?** For every row above: the file:line that does it, or "not met" and why.
2. **Duplication.** Any function, query, formatter, colour, label, connection setup or refresh path that exists twice or
   more in the range's files, or that the range copied from elsewhere in the repo. Name both places. Include duplication
   the range touched and left.
3. **Correctness** with a concrete failing case: group order, a sort that breaks, a deadline on the wrong row, a reload
   that loses state, a race between the priority upsert and the notes MERGE (`Kor.Operations.Data/SqlWorkloadMeetingStore.cs`),
   Priority 0 rows leaking into any P1-P5 list, total, chip, report or export, carry-forward copying the wrong rows,
   the past-deliverable count double counting.
4. **Migration 013**: safe, re-runnable, and in agreement with `EnsureTablesAsync` on a fresh table; the app's detection of it.
5. **Inspections**: counting rules match the definitions; any double count; reads KorInspections the way the rest of the
   app reads its databases (`Kor.Operations.App/App.config` connection `KorInspections`, credentials from the environment);
   anything that only works on one PC.
6. **Tests** that claim more than they assert; asks with no test.
7. **Dead code** left by the range.

## Answer format
One table per task. Each finding: `ID | BLOCKER / MAJOR / MINOR | file:line | what is wrong | concrete failing case, or
the two duplicate locations | suggested fix`. Then what you did NOT check. No praise; no description of the code except
as evidence for a finding.

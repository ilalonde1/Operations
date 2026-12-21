# Operations - HANDOVER

## STATE NOW - 20 Dec 20:58, date read (session a484950d, Operations lead; before Ian's reboot). Read first.

**Where it stands.** Nothing of mine unpushed or half-done; local develop fast-forwarded to origin 188d2fba (other leads'
work). No Debug app or test host of mine running. Not released firm-wide (Ian's word, after Christmas).
- **Row 10365 DONE** 19:21 on Ian's words "I've already said the grades are good."
- **Ian's PC (KOR-1001) runs develop 0e723ba1**, installed 19:21 on his "give it to me": Release win-x64 self-contained,
  881 of 881 hash-equal, dll.config kept (no new key needed); undo = _Publish/_Ops/App/rollback_20261220_192109 (#157362).
- **Test failures:** the 5 Standard Details code scans were sent to the SD lead on Ian's word; SD confirmed all 5 are
  theirs; row 10411 was closed 20:14 (Operations f410eb74, 5 scans pass, #157529). The 6th, IntelReadService (BD, mine), is **board row 10410** (live data for a
  hard-coded org now empty; regionRollup test has the same weakness).
- Omar US-entry dossier: Ian decided 18:2x "leave" - stays untracked, never to GitHub (#157101). Not waiting on him.

**NEXT - Ian's choice, 20 Dec 20:5x, before the 20:58 commit (#157535): board row 10431, a how-to + videos for Financials so he can release it to
partners.** "I think my next steps are a how to and some videos so I can release the financials to partners." Reuse the
Standard Details V41 how-to method, do not build a new pipeline: Framework lanes/2026-12-18/ PLAN-SD-HOWTO-V41-FILMING.md,
PROGRESS-SD-HOWTO-V41-FILM.md, BRIEF/PROMPT-SD-HOWTO-V41-PREP.md, BRIEF/PROMPT-SD-HOWTO-FRAME-CHECK.md,
LEDGER-SD-HOWTO-FRAMES.md; scripts in Documents\KOR Demo Videos (record #157007). Order: (1) read those; (2) write the
outline - which partner question each video and page answers, which screens (Overview bar + views, Budget assumptions,
Analytics & Insights incl. Performance Summary grades, trust box, review sheet, Staff Utilization, Collections, KPI
Dictionary) - and ask Ian: live firm numbers or a fixed snapshot, and may staff names appear; (3) film on KOR-1001 only on
his go; (4) frame-check every picture and video; (5) nothing to partners without his word. KOR-1001 already runs the
current Financials (0e723ba1).

**After that (small):** row 2462 only owes its last check - fix fee92ab9 is on develop and deployed, staff sync ran 30 Nov (25 active, 39 deactivated; #141862, #145176); read one live report's recipient list back with 0 former staff, then close. Then 8517 (Jim's
Friday reminder email); 10410 when convenient. Board: 17 open + 10410 + 10431, 20 blocked.

**Earlier this session - Row 10373 DONE** (closed 19:12 with evidence): origin/develop 15a42def. Rename to "Analytics & Insights" (window, Help,
launcher card, Ask provider, KPI Dictionary category 41 of 41) + the Financials Overview bar as cards (Which projects? /
Budget assumptions / views / OPEN IN ITS OWN WINDOW / totals under Money, Hours, Remaining work). Reviews 5826-5832
approve, every minor fixed. Looked at in the Debug app (closed through its window after). Not released. The budget-rates
tooltip was corrected, not kept word for word: it said most budgets are peer-based, but Target Rate is the default.
Fast app suite: 1564 pass, 6 fail = the same 6 at 922b46db (5 repo scans flagging Standard Details files, IntelReadService)
- 5 of them SD code scans (fixed by the SD lead, row 10411); IntelReadService is mine (row 10410).

## EARLIER TODAY - 20 Dec 18:26 (session b52e9c92; superseded above: row 10373 is done)

**Where it stands.** origin/develop = afafe465 + this handover commit; nothing of mine unpushed; 0 tracked changes. Ian's PC
runs develop d95ed9f0, installed by the SD lead at 16:43 (#157095): all of today's work except the review-sheet button
fix (afafe465), which arrives with the next install. My Debug app (pid 8764, Performance Summary) may still be open:
close it through its window before launching another (one copy at a time).

**NEXT, in order:**
1. **Board row 10373 (#157098, Ian 18:2x):** rename "Historical" to **"Analytics & Insights"** wherever a person sees it.
   Ian: "it's more than just performance and projects - there's client info as well". That means the Financials launcher
   button, the window title (HistoricalAnalyticsWindow.xaml:8), the Help title (HistoricalAnalyticsHelpWindow.xaml:4),
   Help/Ask text, the Ask provider name (HistoricalAnalyticsViewModel.cs ~1157), and the KPI Dictionary category if it
   shows "Historical" (Financials/MetricDefinitions/Definitions.Historical.cs, not checked). Class names stay. Grep
   HistoricalAnalyticsBtn_Click for every entry point first.
   Then the **Financials Overview top bar** (FinancialsWindow.xaml ~100-230, tab row, KPI strip), all four of Ian's picks:
   - a "Which projects?" group: Hot list (60) / All active, each with a one-line description;
   - the Eng/Draft/Target rate boxes, Peer-Based/Target Rate and Recalculate behind a "Budget assumptions" button, plain
     labels, keeping the existing rate tooltip text (lines 170-186);
   - the tabs as cards with a one-line description, and Staff Utilization / Analytics & Insights / Collections as separate
     "Open in its own window" cards;
   - the KPI strip under plain headings (Money / Hours / Remaining work).
   No numbers change. Model it on the Historical filter bar (HistoricalAnalyticsViewModel.FilterBar.cs + its XAML). Done
   when it's tested, reviewed, pushed and looked at in the Debug app.
2. **Row 10365:** Ian's look at the grades (Performance Summary). Close it with his words.

**Done today (session b52e9c92), all reviewed (5782-5819) and pushed:**
- filter-bar VM test;
- YoY "in progress" label (#157079);
- Performance Summary made plain (#157088);
- billable-time trend, shown not scored, built after its stability test; value trend and job consistency dropped (#157087);
- Workload Pattern removed (row 10371 done, #157090);
- passwords: row 10372 dropped on Ian's word (#157091);
- "Why you can trust this grade" box + a review sheet per person (Review sheet (PDF) button; Documents\KOR Review Sheets)
  (#157094, #157096).
Ian on the sheet: two pages is fine; do not squeeze to one page.

## EARLIER TODAY - 20 Dec 14:29 (session 458ed34b; kept for its detail on the grade)

**Where it stands.** origin/develop = 22b3dba4 at 20 Dec 15:0x (d273f998 at 14:29 held the SD session's 10369/10370 work); none unpushed;
the working tree holds only other sessions' untracked docs. **NO RELEASE until Ian says** (#157032): his desktop shortcut
runs the INSTALLED app (C:/KOR-Operations, 18 Dec 20:28), so he sees none of 19 Dec's work there; show it from a Debug
build of develop (close any other copy first - single instance; the SD session asked for the window on 20 Dec, closed 11:30).
BD stays off (#156700); financials only.

**Row 10364 DONE** (closed 19 Dec 14:31:52). **Row 10365 OPEN - the only thing owed: Ian's look at the grades** in
Historical > Performance Summary, then close it with his words. The grade as built (all live, all reviewed, all pushed):
- Score = 75 + 0.4 x (billable % vs typical) + 0.6 x (value vs typical); typical = the MEDIAN graded person of the role on
  EACH measure; 24-month window; Engineering / Drafting by hours; partners graded like everyone (#157036); n/a under 500 h.
- Billable % = project hours + BD/marketing hours (99999-10/-01) at BdCreditWeight 0.5 (#157043, Ian "not the same weight")
  over available hours (leave out). Standard Details 99999-14 stays non-billable (Ian). No regional adjustment (#157048).
- Value = ridge "adjusted plus-minus" (ContributionModel) of project billed $/hr vs fee-band median, since 2020.
- Left out (App.config EmployeeSummaryExcludedIds): Ian E0036, Daler E0050, Tyler E0044, Ken E0003, Jeremy C0062/P0015.
- Each person: bold one-line synopsis, bullet explanation, green "Actions to improve" card (hours a month to typical +
  points, where other time went by Deltek name, weakest job size / job first). "How to read the grades" box defines
  typical and the methods. Live 20 graded: JB 86, JM 85, Omar 83, Jim 80, Islam 80, Rory 74, ... Kevin 60, Conor 56.
- View renamed "Performance Summary" (#157051). Historical filter bar rebuilt (#157054): view cards, quick picks, grouped
  filters, search hint, removable tags + Clear all + "N of M projects shown" (HistoricalAnalyticsViewModel.FilterBar.cs).
- Ask box ("What The Heck Does All This Mean!?!") removed from all 5 windows (#157045).
- Plain-English one-pager: docs/KOR-Staff-Grading-HowItWorks-2026-12-19-v5-web.pdf (v1-v4 kept beside it).
- Evidence (read-only, KOR_FINANCIALS_RENDER_LIVE=1, run each test ALONE - config is read once per process):
  HistoricalEmployeeSummaryLiveTests: LiveEmployeeSummaryHasOneRowPerPerson (scores, synopsis, actions), LiveBdHours,
  LiveRegionEffect, LivePredictiveValidity, LiveSplitHalfReliability.

**DONE 20 Dec 14:36 (Ian: "yes, fix the server list", #157074):** KOR-APP01 Mcp appsettings.Production.json
EmployeeSummaryExcludedIds = E0036,E0050,E0044,E0003,C0062,P0015 (backup beside it: appsettings.Production.json.bak-20261220-
exclusions; file parses; service Kor.Operations.Mcp stopped/started over CIM, /health 200). Not checked through a tool call.
NOTE: the server runs MCP 0.5.1+ce8b9e5e (November) - its grading is the OLD rule until MCP is redeployed with the release.
**Waiting on Ian:** (1) release (app AND an MCP redeploy per docs/runbooks/Kor.Operations.Mcp.deploy.md); (2) done above; (3) who sees grades (Jim X26)
before the PDF is shared - it names the five left out; (4) main branch far behind develop; (5) optional rule-version column on
dbo.EmployeeScoreSnapshots.
**20 Dec 15:0x (session b52e9c92), Ian's four, origin/develop 8e9b1b24, every commit reviewed (5782-5787) and pushed:**
item 1 DONE filter-bar VM test HistoricalFilterBarTests (22 facts, mutation-checked; on screen: Active jobs -> 264 of 10,019
+ tag, Clear all -> 1,183). item 2 DONE 16:0x - Ian "Remove the row" (#157089): Workload Pattern was CV of hours ACROSS PROJECTS, 20 of 20 graded
Erratic (1.29-2.61, LiveWorkloadPattern); removed everywhere (screen, MCP, Ask prompt). item 3 DONE YoY $729/hr is
real (94% of 2026's fee on active jobs, lump sums barely started): labelled - Fee Active column, amber $/Hr over 50%,
detail note, MCP tool + Ask prompt; one ProjectStatus.IsActive rule (HistoricalYoYTrendLiveTests). item 4 WAITS ON IAN,
row 10372: App.config passwords -> per-login machine variables via EnvironmentSecretOverrides; rotation vs his D7.
**20 Dec 15:5x, origin/develop 1a9b3508 (reviews 5793-5800):** Performance Summary made plain on Ian's four picks
(#157088: filters hidden there, grid Name|Grade|Score|Role|Billable time|Projects, plain how-to-read lines, method in
Help, start cue). Ian #157085 "Do 1 and 2 ... not BAD data": billable-time TREND built (EmployeeTrend, shown not scored,
band 3.1); value trend and per-job consistency DROPPED as unstable (#157087, LiveTrendAndConsistency). Row 10365 still
owes Ian's look. The SD lead installs develop on Ian's PC and cleans up after this (#157086).
**Traps:** single-instance app; the Historical window is owned by Financials (find it by process + exact title through UIA
Descendants); a UIA Select on a WPF ComboBox / ListBox item can silently not take - read the selection back after every
pick; run the live tests alone; a stray `cat` waits on stdin forever.

## STATE at 19 Dec 22:06 (session 458ed34b, history of the 19 Dec grading work - superseded by STATE NOW above)

**22:06 adds (origin/develop 6ec6815f, reviews 5750-5757):** "Employee Summary" view renamed "Performance Summary" (Ian,
#157051; PDF v5). No regional adjustment to grades (Ian #157048; LiveRegionEffect readout: Conor 0.57 Okanagan-named vs 0.58
elsewhere). Historical filter bar rebuilt (Ian "yes", #157054): view cards, quick picks (Active / Closed / Latest year /
Year before / Fee $25K+ / Every job), filters under "Which projects?" / "Who?" / "What kind?", search hint, tags with x and
Clear all and "N of M projects shown" (HistoricalAnalyticsViewModel.FilterBar.cs). Driven on screen; no VM unit test (owed).

**19:34 adds (origin/develop e04cf3d5, reviews 5746-5748; #157045):** each person gets "Actions to improve" in its own
green card under a bold heading (GradeReasoning.WriteActions: project hours a month to typical + points, where other time
went by Deltek name, weakest job size / job to look at first). BD / marketing hours now count at BdCreditWeight = 0.5 of a
project hour (Ian: BD "not with the same weight as project work that is directly billable"; live Jim 80, Islam 80, Conor
56). Standard Details (99999-14) stays non-billable (Ian). The Ask box ("What The Heck Does All This Mean!?!") is removed
from all 5 windows that had it (Financials, Historical, Staff Utilization, PM Capacity, Workload Meeting). PDF v4.

**17:51 adds (origin/develop 8f1d7772, reviews 5739-5744):** Employee Summary has a "How to read the grades" box (typical =
the median on EACH measure; methods: utilization per Deltek Clarity A&E study, ridge "adjusted plus-minus"), built from the
grading constants. Each explanation is bullet points (Ian: "maybe some bullet points?"). BD (99999-10) and marketing
(99999-01) hours count as productive in billable % (Ian "yes", #157043; BdHrs shown apart; live Jim 79->82, Islam 79->81,
Conor 56->57). No separate BD weight: Ian was told wins are the fair measure and need pursuits logged first. PDF v3
docs/KOR-Staff-Grading-HowItWorks-2026-12-19-v3-web.pdf (v1, v2 kept). Evidence readout: LiveBdHours.

**15:39 adds:** Jeremy Atkinson left out of grading (Ian: "Remove Jeremy - he's a consultant now"; App.config C0062,P0015,
7cc2e3d3; 20 of 20 on screen, Jeremy absent). One-page plain-English PDF docs/KOR-Staff-Grading-HowItWorks-2026-12-19-web.pdf
(8eda4da2, opened for Ian; it names the five left out). Pushed origin/develop 8eda4da2. Review 5733 notes: App.config holds the
McpServer.Password in plain text (pre-existing, not this work's).
**16:39 adds:** bold one-line synopsis tops each person's grade explanation (Ian: "add a succinct synopsis - even one line in
bold"; GradeReasoning.Synopsis, a651537d + f59f61ee, reviews 5735-5736; panel, hover text and Ask AI). Seen on screen.
Compensation's pay rows still leave partners out (IsPartner), so grading partners changes no pay figure. origin/develop c80122a7.

**Un-parked for financials only** (Framework lanes/2026-12-18/HANDOVER-OPS-FINANCIALS-JIM-CALL-3.md). BD stays off (#156700).
Ian 19 Dec: "Fuck the christmas break" - the hold is off, but **NO RELEASE until Ian says so** (#157032). App zip is his call.

**Pushed: origin/develop = e1da6a4c (pushed 19 Dec 15:24:56); this handover commit comes after it** (session 0370f7ac: 13 commits, reviewed approve 5701-5721, plus merge 66ed5460 and handover 2ef394b6; session 458ed34b: ac574757, aef917a8, handovers b12f1830 + 1a26832b, partners 38a506b0 + f80c280b + e1da6a4c, reviewed approve 5724-5730).
- Row 10364 (Jim call fixes): X33 Draft% column (Fee Band / Construction Type / Year grids + panels); X32 one row per
  person (EmployeeIdentity folds an inactive Deltek ID into the one active ID with the same name: Mark P0011->E0062,
  Jeremy P0015->C0062); X8 Staff Utilization period picker (4/8/12/26/52 wk, YTD; default 12 wk). **DONE 19 Dec 14:31:52** (row closed)
  (session 458ed34b): all three looked at in the running app; one fault fixed (YTD subtitle said "over the last Year to
  date") in ac574757 + aef917a8, pushed; row closed with the evidence.
- Row 10365 (grading for reviews, Ian "as accurate as possible"): Employee Summary grade rebuilt in place. HOW: billable %
  of AVAILABLE hours (leave 99999-03/04/05/06/12 out), last 24 months; value = ContributionModel (ridge "adjusted plus-minus"
  of ln(project billed $/hr / fee-band median) on team hour shares, every project since 2020, lambda 8, 80% range); each
  vs the typical (median) graded person of the role (Engineering/Drafting); score = 75 + 0.4(b-100) + 0.6(v-100); band
  Above/Typical/Below only when the whole range is; GradeReasoning text per person (detail panel first block + Grade
  tooltip); <500 production h = n/a. **PARTNERS ARE GRADED like everyone** (Ian 19 Dec 15:0x "I WANT partners included in the
  grading" / "Why are we grading them differently?", #157036; 38a506b0): Engineering or Drafting by hours, no Partner group;
  live 21 of 21 graded (JB 87, JM 86, Jim 80, Rory 75, Szymon 73 Drafting, Jason 69, Kevin 61). Ian's 15:03 screenshot was the
  INSTALLED app (C:/KOR-Operations, 18 Dec 20:28, old letter grades): he has not seen this build unless it is open for him. Exclusions E0036 Ian, E0050 Daler, E0044 Tyler, E0003 Ken (App.config).
  Evidence (HistoricalEmployeeSummaryLiveTests, KOR_FINANCIALS_RENDER_LIVE=1, read-only): predictive 0.65 vs 0.46 simple,
  billable 0.80 (#157026); split-half (#157021, #157025); dead ends #157020 (no per-person billing), RPAssignment 0 planned
  hours, LD comments 2%. Before partners were added: Omar 91 above, Conor 61 below, 12 typical (#157033); with partners in the
  Engineering group the typical moved (Omar 83, Conor 56). Compensation reads only current-rule scores of the newest quarter
  (n/a -> baseline 75). Row stays open for Ian's look at the new grades.

**Waiting on Ian:** (1) release; (2) KOR-APP01 MCP setting McpOptions.EmployeeSummaryExcludedIds is still
IANLALONDE,DALERSINGH (matches nobody) -> E0036,E0050,E0044,E0003,C0062,P0015 (live server, his change; until then Ask AI still grades all six); (3) optional migration: a
rule-version column on dbo.EmployeeScoreSnapshots (today "current rule" = |score - ScoreFromParts(parts)| <= 0.5);
(4) main branch is far behind develop (#156649 era; the SD session raised it); (5) Outlook ribbon rename a6ffca5e ships
with the next release. Jim-call items still open on people: X26 who sees grading; X34/X35 Deltek categories; X18 meeting.
Not done, noted: "Workload Pattern" shows Erratic for most people (Jim X39) - threshold unreviewed; row 10356 left open
(13 gated SD tests never run - told the SD session).

**Traps:** the app is single-instance - close Ian's installed app before driving a debug build; the Historical window is
owned by Financials, so find it with EnumWindows, not UIA root children; tools/BigTicketDiff/Interact-App.ps1 drives clicks.
A command with a stray `cat` waits forever on stdin (cost a 10-min hang 19 Dec).

## STATE at 15 Dec 18:13 (session 1534a567, Operations lead; parked by Ian).

**PARKED.** Ian 15 Dec: "I'm going to come back to all of this but close it for now". Every row stays open; start nothing until Ian
says so. BD waits too: "I don't really want to focus on BD right now" (#156700), so do not propose BD work.
What session 128dfbb9's handover lacked is in #156696 (six failing feeds with their errors, the scan files on FS01, promises).

**Nothing of Operations' is running.** The live checkout is on develop; Operations' last code commit is 3c9afbeb, pushed. ANOTHER SESSION
(the 15 Dec server patching, NetworkOps' work) commits in this same checkout: 336b2e23 and the changed tools/NetworkOpsMaint/ files are
its own. Read the push range first. Full record: LaneState of 15 Dec, and the rows named here.

**How Ian wants it (said 15 Dec):** plain words; show the list itself, not a summary of it; a plain error is fixed, not asked
about; but before BUILDING anything, say in a sentence or two what and why. Never call a thing a Financials fault that is not.

**Done 14-15 Dec**
- V38 Standard Details and sd-publish-speed are on develop (row 10264); release/v38-sd-publishers takes no more commits. Code
  only: no zip. The old Python guard hooks are gone from this repo; their checks run in kor (row 10071).
- 37 stale board rows dropped (#156659). Do not raise them again unless Ian does.
- Billed totals (row 1630): no app query had the fault. Only the 1 Oct Graham dossier (sent, left as it is) and three BD notes,
  now corrected. Fees invoiced = IN rows at revenue accounts, never ABS (#156663).
- APC tender job (row 1572): it logged success while signed out. Fixed, live on APP01 since 15 Dec 17:11 (99972c92, #156689).
  Rollback copy: _Publish/_Ops/Opportunities/20261206_133724. Blocked until a real APC pursuit shows a failed run.
- RDS01, APP01, DC01 and FS01 were updated and restarted on 15 Dec by another session; that the patch took was not checked here.

**When Ian comes back, in the order offered (session plan, not ruled on)**
1. Read-only check of three things due by now: the Friday reminder (row 8517, first due 4 Dec), the report list append (row 8515,
   first due 1 Dec), report emails to former staff (row 2462).
2. Temp cleanse (row 10336, #156679): check group B before the Christmas break; the Drafter session owes the line-by-line answer
   on group C, all KEEP until then. Delete NOTHING without Ian's yes on the day.
3. The Opportunities login can write the brain tables (row 9278): show Ian the plan first.
BD rows 1582, 1580 and 1591 stay open and wait for Ian. Both Veeam copy jobs were reported failing on 15 Dec (NetworkOps row
1557, #156695); not rechecked.

**RDP Residence 270654 is closed** on Ian's word (#156698): do not raise it again. **Not checked:** CEQAnet after its 403 of 6 Dec.

**Traps**
- The untracked files in docs/ are Operations' and kept on purpose (RDP Residence, Omar US entry v3, Standard Details how-to). Leave the
  three stashes alone.
- Kor.Opportunities.Data.Tests, which the Worker publish script runs, fires the real portal jobs on live (#156692).
- The full App.Tests suite hangs in a session (#117872): run it filtered. This repo has no .sln: build per project.
- A BD total for a client needs each job matched to its own client; a 5-digit prefix mixes clients.
- C:\VIsual Studio Projects\Operations-merge-back is a leftover that nothing uses; it goes with row 10336.

## STATE at 6 Dec 12:26 (session 217fc379, "DCC BD meeting" + row 9663). The DCC package was sent by Ian on 6 Dec (#151067).

**DCC BD meeting of 4 Dec (Jim, Conor, Omar) - package DONE, NOT SENT.** `docs/KOR-Defence-Canada-BD-Meeting-Synopsis-2026-12-04-web.pdf`
(7 pages, every page looked at): what was said, where it is in the app, and the 17 real DCC opportunities (incl. NORAD Northern
Basing, 4 sites each "may exceed $5B"). Ian ruled (5 Dec) that Part 2 says the APP HAS the DCC fields. Who sends it and where it
goes on M: is Ian's call. Sources in Desktop\DCC.

**Row 9663 DONE (board evidence holds the numbers).** DCC postings carry value, province, scope, delivery model, security, route
and APN dates; DCC awards load monthly (source DCC_Awards); in the app DCC jobs are ordinary Opportunities rows with Value, Route,
Security columns and "Defence (DCC)" in the kind filter (Ian 6 Dec, #151056). Live: migrations 390 + 391, Worker from 41adf3a5,
origin/develop 27b4becf. Built by Codex rounds 1-6 (docs/codex/CODEX-DCC-DECISION-FIELDS*.md), the lead verified and ran
`dcc-backfill [--repair]`. Ian's yes for live steps: #151052. **Ian's call, open:** the app zip so staff see the columns.
Left minors: review 4821's three (two Codex-note wordings, a whitespace-currency test). Codex runs: launch detached from
PowerShell (`Start-Process cmd.exe /c codex exec -C <worktree> -o <file> ...`); a background Bash launch hit sandbox
"Access is denied" (#151054); close any app you launched from a worktree's bin before testing there (#151057).

**Still owed from before:** RDP Residence 270654 (row 9104, docs/BD-Submissions-2026-12/ uncommitted in the main checkout)
awaits Ian/Rory; CEQAnet answered 403 on 6 Dec 04:30 (first failure in 5 weeks) - a board row if it fails again on 13 Dec.

## STATE at 30 Nov 19:09 (session 18bfa6e7 "BD for Rory", Operations lead; closed by Ian).

Two Operations sessions worked on 30 Nov: 18bfa6e7 (Orion, this block) and b7ff4beb (DCC synopsis, the block below).
Nothing is running. Every fact was read on 30 Nov or cites its commit, record or board row.

**Orion Construction for Rory Beirne - DONE AND PUSHED.** Rory asked (30 Nov email) what KOR has done with Orion.
- **Use only v4:** `docs/dossiers/KOR-Dossier-Orion-Construction-2026-11-30-v4-web.pdf` (8 pages) with the claims ledger
  `docs/dossiers/orion-construction-2026-11-30-claims.md` (every claim, source, verdict). v1, v2, v3 sit beside it and
  are WRONG or incomplete; Ian has not said to delete them. Nobody has sent anything to Rory.
- **What it says:** KOR has two live jobs with Orion as GC, never as client: 31165-01 7883 199 St (Jason Stuart) and
  70063-01 TELUS Regent (John Markulin); 461 distinct filed emails. Orion's Richmond ask = Riverport, 14111
  Entertainment Blvd (DP 24-012108): Orion is owner's rep and CM, contact Jeremy Paquin, no structural engineer on the
  drawings, rezoning not adopted through 23 Nov. Rory leads KOR's modular jobs. Court Services Online: 10 civil files
  naming Orion, 5 started by Orion, 8 since Apr 2025 (Ian ran that search and WorkSafeBC, which was nil).
- **Brain:** orgs 271670 -> 28030 merged (BdCanonicalDedup); migrations 385-389 applied to live KorOpportunitiesDb, each
  run twice with the second identical; BdIntegrityCheck 1 error 39 warnings before and after (read after 387; not
  re-run after 388/389, which touch no org or person identity). Org 28030: 20 people, 11 works, 7 live facts, a CRM
  engagement for Rory with a next-action date of 4 Dec that this session chose.
- **Board:** 8944, 8957, 8959, 8988 done. **8958 OPEN** (owed check: one tool that answers "what have we done with
  firm X" from Deltek AND filed email by domain; the first answer missed TELUS Regent by reading Deltek alone).
- **Still open on Orion (in the dossier, except the second, which only the ledger says):** CanLII not searched
  (CAPTCHA); the court search not run under "Orion Construction" or for Astria; what each claim is about (pay-per-file; 268781 and 257329 first); only Orion can
  say whether it is Riverport, who the engineer is, what "modular" means, who the hotel is for.
- **Spend:** Apollo 15 credits, Hunter 1 search. Ian's yes covered one counts-only tenant mail search; no mail was read.
- **Left on disk, not tidied:** the scratchpad of 18bfa6e7 (trim scripts, dry-run SQL) and TEMP folders orionpdf,
  orionpdf2, orionreg, orionqa*; nothing in them is needed - the ledger and migrations carry it.

**PUSHED 30 Nov 19:26, on Ian's "OK - please push".** origin/develop = e0d66f77, a merge of origin into local develop
made and pushed by session a0dd7e12 in this shared checkout. Read 19:3x: `git ls-remote` gives e0d66f77; the 14
commits of 18bfa6e7 (12 Orion, 73d9b75d to 9443c001, reviews 4259, 4271-4273, 4275-4278, 4298-4300, 4307; 2 handover,
ecd611d4 and 87d68d62) are all ancestors of it; local develop was 0 ahead. The TRAP below describes the state before
that push; its cherry-pick method stands for the next time.

**Lessons:** a firm-history answer reads filed email as well as Deltek (check owed: row 8958, record #145013). Three
more with their check owed on **row 9001**: filed-email counts are DISTINCT messages with an address counted once; a
dossier never ships a "not verified" list of things a record could answer (Ian: "so fucking VERIFY it"); the CAPTCHA
registries (WorkSafeBC, CSO, CanLII) need Ian at a browser - give him the three steps before calling a dossier final.

**Owed, in date order (detail in the 29 Nov section below):** Tue 1 Dec: read the first MoveReportsToEor run (row
8515) and dismiss the 35 junk alert rows (row 1573). Fri 4 Dec after 07:00: read the first Friday reminder (row 8517),
and only then ask Ian for "deploy FileSync" (rows 8519, 2445). Row 2462: the 12 BD owners among the 25 and the next
report's recipients. Any time: rows 8533, 8958, 9001 and the board (41 open, 32 blocked, read 19:09, before 9001).

### 30 Nov 16:43, session b7ff4beb (DCC synopsis)
- **DCC webinar Day 2 synopsis (row 8931, closed 13:58).** `docs/KOR-Defence-Infrastructure-Industry-Days-Synopsis-2026-11-10.html`
  and `-web.pdf` (16 pages, seven sessions from four recordings), built as Day 1 was; each section checked against its
  transcript and slides by a separate helper, every page looked at. On origin/develop as ONE commit 389a6367 (review
  4284 approve, five minors not fixed - they are in its Summary). Server
  `\\KOR-FS01\Management\Business Development\DCC Webinar - 11-09-2026` (Ian's M:): `Day 1` = the three 9 Nov recordings
  and the Day 1 PDF; `Day 2` = the four 10 Nov recordings and the Day 2 PDF; the agenda PDF and `Presentations` are at
  the top level (they cover both days; Ian did not rule on moving them). Transcripts sit beside the recordings in
  `C:\Users\ilalonde\Videos`.
- **The synopsis tools are in the repo now** (same commit): `tools/transcribe_recordings.py` (also .mkv and others, an
  optional name prefix), `tools/regroup_transcript.py`, `tools/BdReportBuilders/build-event-synopsis.ps1` and the helper
  brief `event-synopsis-brief.md` beside it. Day 1's scripts had lived only in a scratchpad and were lost.
- **Owed item 1 below is READ, 16:42:** the Worker log line at 05:15:01 says `staff=25 registered=25 deactivated=39
  firstNameBridged=0 ambiguousNames=1`, and `opportunities.BdStaff` holds 25 active and 39 inactive `deltek:emmain` rows
  (plus 4 `deltek:firstname-match` and 2 `ian-verified`, inactive, last touched 15 Oct). That is the 64 to 25 expected.
  NOT checked: that the 12 BD owners are among the 25. Row 2462 stays open: its finish line also wants the next report's
  live recipient list read back with 0 former staff.
- **Ian's rules from today:** a superseded edition of a deliverable is not kept as `-v1` when he says drop it ("Get rid
  of the v1"); scratch work is cleaned up and anything reusable goes into the repo; one clean commit.
- **TRAP - this checkout, before any pull or push:** local develop carries 8 unpushed commits of ANOTHER session (Orion
  dossier; first 73d9b75d, last 05298972) and is far behind origin. My synopsis commit sits on top of them locally as 032062d5,
  patch-identical to the pushed 389a6367, so a rebase onto origin drops it. To push only your own work past someone
  else's unpushed commits: cherry-pick it onto origin/develop in a temporary worktree, run kor_review there, `git push
  origin HEAD:develop`, remove the worktree (record #145173).

## STATE at 29 Nov 19:59 (history, moved out of STATE NOW on 30 Nov so the start page holds it whole; its Owed list is still live)

Session 1df6ab77, Operations lead, took over from b29f5df2 at 19:00. Unchanged since, except owed item 1.

Every fact here was read on 29 Nov by one of those two sessions (git, board, live DB, the share, APP01, the fleet
through NetworkOps), or cites its commit or record. The day's longer account is in git history of this file (c76e7d55)
and in the records.

**Closed 19:00-19:59 on Ian's "get this stuff closed up" (origin/develop = 77b0fb37, 13 commits, reviews 4073-4077,
4083-4087, 4100, 4101, 4103 approve; app tests 1403 passed, 2 opt-in skips, 0 failed of 1405; FileSync 104 of 104;
Architecture 28 of 28). NOTHING here is deployed: the app changes ride the next app release, the FileSync change the
next FileSync deploy.**
- Board: 8530 (V35 release), 8516 (Drafting Mgr column), 8528 (nine PM Tools leftovers), 2449 (one SQL helper parser)
  and 2446 (plain-text secrets: Ian "leave it") are done. New: 8532 (26 of 62 prioritised jobs are off the Deltek hot
  list - Ian raises it with Jim) and 8533 (seven review minors left open tonight).
- Code: New Meeting's notes-save race and its write-order twin (15033dc3, 0423df42, 77b0fb37); export/open/scroll
  logic in WorkloadMeetingWindowFlow with tests; 37 inline shell-opens through Shared/ShellOpen with a guard test;
  oq.py holds the one parser and oqwide.py is a shim; the PM Tools spec's section 4 re-read, 30 of 30; the Architecture
  tool no longer walks `.claude/worktrees` (it failed 9 of 25 on develop from that one cause).
- Live data, on Ian's yes: of the 990 job-note rows in KorTransmittals, 560 held only blank space and were set to NULL
  at 19:18. Read back: 0 blank, 428 with text, 562 NULL (the 560 plus 2 that were NULL already). Migration 013 read as
  applied on live.
- The FileSync Monday deadline emailer copy is deleted from code (869d90e2, row 2445, Ian's yes). The live Monday email
  is the IIS app's (4 sent on 23 Nov). The disabled FileSync.Jobs row stays, inert.

Ian, 29 Nov: questions go to the Framework coordinator (session framework-62 at 19:01, when a message to it was
delivered; the name changes with its session) FIRST; to Ian directly only for what needs his
hands or when he is talking in this window. Anything he must paste or run is given in full where it is asked (#141703).

**Live now**
- **V35** (app 2026.11.29.2, V35.zip SHA256 72A4757E...57D12C7, built from 772ae786; V34.zip kept as rollback) is on 27
  fleet PCs by the Deploy op since 18:46 (actions 12426, 12427-12452), read back 27 of 27: exe version, dll hash equal to
  the staged build, 1,519 files. It is V34 plus the Drafting Mgr column (bebbe464) and the report mapping active staff
  only (app half of fee92ab9). Left off on Ian's word, as for V34: KOR-302N, BOARDROOM, KOR-BK01, KOR-PERFORM2. Six PCs
  have no agent. No server was sent the op. The no-window deploy route: POST /api/deploy/run on the NetworkOps service
  with a `netops token` bearer, certificate pinned as the CLI pins it, device list as an array. The op closes Outlook and
  does not reopen it. NetworkOps service redeployed by its lead from 772ae786 (their row 8529).
- **KOR-1001** is on V35 too, from the shipped zip, 18:37, no purge, config kept; rollback
  `_Publish\_Ops\App\rollback_20261129_183656`.
- **FileSync 1.0.13+6b8ce89f** on APP01 since 16:49 (rollback `_Publish\_Ops\FileSync\20261129_140708`). It carries the
  report-list append (N4) and the new job WorkloadFridayReminder, which is LIVE (Mode Live since 16:53): Fridays 07:00,
  one email from jdesroches@ to the PMs and drafting managers of the Deltek hot list (16 people, 61 jobs on 29 Nov).
  Send-as proven: a test send from Jim's mailbox to Ian arrived.
- **BD Worker 1.0.9829.1099 (fee92ab9)** on APP01 since 18:20, by tools/publish-opportunities.ps1 then
  tools/deploy-opportunities.ps1 from the clean worktree: 5 of 5 assemblies changed and verified, production config
  untouched (79 bytes, 4 Sep), 0 errors in 393 log lines after the restart, 0 failed and 0 unfinished ingestion runs.
  It replaces the 21 Oct build, so it also carries the V29/V30 Worker-side fixes row 1573 was waiting for.

**Owed, in date order**
1. **READ 30 Nov 16:42, counts as expected (see the 30 Nov block above); still owed on row 2462: the 12 BD owners among
   the 25, and the next report's live recipient list with 0 former staff.** As written 29 Nov:
   Mon 30 Nov after 05:15 - read the staff sync's first run (row 2462). Expect in the Worker log
   (`\\KOR-APP01\C$\ProgramData\KorOperations\Opportunities\logs\opportunities-20261130.log`) a line with `deactivated=`
   and the keys; expect opportunities.BdStaff to go from 64 active deltek:emmain rows to 25 (39 deactivated - the list
   was read 18:17; Mark Bakhtavar stays active now that Ian put his email on Deltek record E0062). All 12 BD owners are
   among the 25. If the count is far off, STOP and read before anything else. Review 4037 MINORs not fixed: a
   firstname-match row for a leaver is not deactivated; no floor on how many one run may deactivate.
2. **Tue 1 Dec - read the first MoveReportsToEor run on the new FileSync build (row 8515):** the month's
   Move_Reports_Audit CSV has exactly 1 header and that run's rows; cron is midnight on the 1st.
3. **Tue 1 Dec - the junk alert rows (row 1573), Ian's yes given 29 Nov:** 35 of 135 BDALERTS rows are not dismissed
   (not 10), all APC system emails, 0 with a CRM engagement, the newest created 27 Nov 00:00 UTC, before the new Worker.
   Read that none was created after Monday's digest (about 00:00 UTC 1 Dec), then dismiss the 35 by the WHERE of
   `Kor.Opportunities.Data/Schema/380_DismissPortalNoticeEmails.sql`, read back StillShown 0, close.
4. **Fri 4 Dec after 07:00 - read the first real Friday reminder (row 8517):** FileSync.JobRuns and the service log,
   recipient count, 0 left out; then close 8517.
5. **After item 4 has been read, and not before - the FileSync redeploy, on Ian's typed "deploy FileSync"** (the
   outgoing lead's recommendation, given to Ian 29 Nov: do not ask him for the deploy word before then). It carries the
   one mail sender (row 8519: 9e3123b4, reviews 4046-4047) and the removal of the dead Monday emailer (row 2445:
   869d90e2), so the mail sender has six callers, not seven; FileSync tests 104 of 104. Not on the server. After the
   deploy, read that Quartz registers one job fewer, then: set WorkloadFridayReminder to Shadow (no script was left for
   that step), fire one manual run (scratchpad fire-shadow.sql is the Command Center's own INSERT into
   FileSync.JobTriggers, with SET QUOTED_IDENTIFIER ON), read the shadow folder, set it back to Live. It MUST be Live
   again before the next Friday run after the deploy (Fri 11 Dec 07:00 if the deploy is in the week of 7 Dec).
6. Any time: row 8533 (the seven review minors), and the rest of the board. The whole board, the rows above included, read 19:59: 40 open, 32 blocked.

**Handed to others:** NetworkOps row 8527 - KOR-101 has none of the four machine settings the app needs to start.

**Traps learned today:** a path written through a non-raw Python string is mangled silently (rule 7 - it happened in
this file; use Edit, or raw strings and count control characters after); a PowerShell helper named H runs Get-History;
an oq.py -i path must be literal or the budget guard cannot read it; kor whole takes OPENED / NOT CHECKED accounting
from the reply text and only from the NEXT turn - do not re-read the flagged output to "open" it; `pwsh -File` passes a
comma list as one string; the staff directory's old "active" meant "has an email" - a count that only says "re-upserted
today" proves nothing about who left; the local install keeps the old dll.config - diff connection names (#140517);
never run tools/release-kor-ops-app-local.ps1 as-is; raw call transcripts stay out of git.
From 19:00-19:59: a helper cannot commit (the commit scope guard reads the lead's transcript) - have it leave its work
staged and commit it yourself by path; a helper worktree is cut from main, 1,131 commits behind develop - tell it to
fast-forward first; hold every merge into develop while a long test run is reading the main checkout; board column
BlockedOn holds 400 characters; `kor record --says` holds 400 and a `query:` source is re-run under a login that cannot
read the board - cite a commit or a run; the Architecture tests need the main checkout, not a worktree, to prove
anything about worktrees.

## STATE NOW (older, SUPERSEDED 28 Nov by a block now in git history at c17be6f6) - V34 (PM Tools revisions + Inspections), 27 Nov 23:0x (session 0f673f6a).

**Ian's decisions tonight (records):** build all of Jim's 27 Nov review-call asks with NO duplication (#140509); hold A8
weekly auto-send, Jim presses Email the report (#140510); screenshots "disregard - mark seen" (#140519); delete the
Inspections Python (done); V34 to everyone Monday 30 Nov. Board rows: V34 items 2433-2442 (built), 2443 A8 blocked,
2444 V34 release, 2445 two Monday emailers, 2446 plain-text secrets in DeltekProjectDeadlines\appsettings.json, 2447
standard details -> Drafter board, 2448 no code outside git, 2449 oq/oqwide duplicate, 2451 Codex audit.
**Code (develop, NOT pushed):** 1c6a5635 -> V34 rows 2433-2442 (98db5124..93cdd7cf, reviews 3818-3832) -> 5426f1ac
(013 gets USE KorTransmittals) -> 5aa1df62 (Inspections card 71a2fcab, review 3834) -> ee849f38 (oq.py OQ_ENV) ->
9f864de2 -> 97139f40 + bf6ec87e (Inspections session: Included column row 2452, its audit fixes row 2453).
Codex audit (docs/codex/CODEX-V34-PMTOOLS-INSPECTIONS-AUDIT{,-RESPONSE}.md): 44 findings, all verified (36 confirmed,
8 partly, 0 rejected) + 4 new. Ops-lane fixes = 10 commits on branch worktree-agent-afe5a5d704db74061 (on bf6ec87e):
reload coordinator (C01/N1/N2), open sections per mode (C02), notes not lost (C03/C04), HOLDLOCK + blank notes (C05/C06),
shared HotlistToggle/PriorityPalette/InspectionDaysSql (per WBS1; Inspections page keys LEFT(WBS1,5) - agreed with that
session), FileSync audit CSV appends not overwrites (N4: needs a FileSync service deploy). Tests 391 of 391 PMTools|Financials.
NEXT: kor_review of those 10 (running at handover), ff-merge into develop, publish + install on KOR-1001 (keep dll.config,
then diff it for NEW connection names - #140517), tell operations-2e (Inspections session, d6f5fd54) so it does row 2454
(Inspections Included/Left on the project page) - it is waiting on that message. Then push (pre-push review gate), V34
version commit + package (tools/deploy-newerforma-app.ps1, record #140391), NetworkOps lead redeploys the service from
the V34 commit (live service carries V31.zip - read 27 Nov), THEN Deploy op. FileSync redeploy for N4.
**Live DB:** KorTransmittals migration 013 applied by Ian 27 Nov (CK_WorkloadMeetingProjects_Priority read back).
**KOR-1001 install:** last by the Inspections session 22:20 (97139f40, #140528). Rollbacks _Publish/_Ops/App/rollback_2026112*.
**Cleanup done:** 55 scratchpad code files + 6 Inspections .py deleted; Framework Codex input folders deleted, the two
CODEX-CLAUDE-WEAKNESSES folders (Ian's typed prompts) moved to C:\Users\ilalonde\Documents\KOR-Private\codex-2026-11-16
(row 2450 closed by Framework). docs/agent-platform/preparation (45,074 files): hash compare vs
\\KOR-FS01\E$\IT\archive\2026-11-02\Operations-docs-agent-platform-preparation was running (result ->
scratchpad prep-compare.txt); delete ONLY matched files, then send framework-a9 matched/unmatched/deleted + what the 12
archive-only files are (row 1262).
**Open, not checked:** Architecture tests (one run inconclusive, #140514 - re-run on quiet final develop); whether every
fleet PC has KOR_DB_USER/PASSWORD for KorInspections.

## STATE NOW (previous) - PM Tools / Workload Meeting, 27 Nov 19:08 (session a4053fa7, ended here).

**Read before working:** brain record #140394 (Framework's whole read of this session: the `kor whole` W3 refusal of
closing rows 2415/2416 was RIGHT, and this session then made a false claim about it - read the full record, not the
summary) and #140389 (lesson: a Deltek column was named without reading the table; the report went out with 0 recipients).

**Shipped (origin/develop `26fd271f`, every commit reviewed APPROVE):** Jim's workload-meeting redesign. Spec
`docs/KOR-PMTools-Redesign-Spec-2026-11-26.md`, sources and Deltek fee findings in its `-sources/` folder, Jim's one-page
guide `docs/KOR-Workload-Meeting-Guide-2026-11-27-v2-web.pdf` (v2 since 29 Nov, 7bdccbf5) (copy in Ian's Desktop\PM Tools). What it does: top list of
prioritised jobs due in 2/3/4/6 weeks from Deltek Projects_Deadlines; CAD/Revit + Drafting Mgr in Meeting Mode; PM order
and totals over prioritised jobs; Group PMs | Drafting Mgrs | Drafters (drafters = drafting hours, labour 20, last 28
days); "Email the report" (HTML Outlook draft, pwsh first, recipients from opportunities.BdStaff); Show $ Detail money
columns (original/extra fee via WBS2 "X" phases, earned = tkDetail.BillExt, cost, ratios) and the "Underwater" marker;
Demos card (side item, \\KOR-FS01\Library\11 IT\KOR Operations Demos). Ian saw every piece on his screen EXCEPT: the
Drafters grouping and the BdStaff email recipients (installed on his PC 27 Nov 10:39, his screenshot not received).

**Release:** V33 = app 2026.11.27.1, version commit `26fd271f` on `3a82b658`, package
`\\KOR-FS01\Library\11 IT\_Applications\Newerforma\New\V33.zip` (SHA256 E5D82056BDAEEA309DC2F5E2CB202CFB9BB13B8234F4CF580A2E55D261C72124,
provenance beside it). Installed on KOR-204 (Jim) by netops 12334 (11:19), read back 12335: version, dll hash, new code
all match. Ian's KOR-1001 install = a local publish of 3a82b658 (same code, no version stamp). Everyone else: V28-V31.
**Ian 27 Nov 19:0x: "will deploy via NetOps".** The fleet route is Command Center > Deploy, op "Migrate / update to KOR
Operations", run by the NetworkOps service on APP01, which still points at V31.zip (per the 29 Oct deploy and V32's
provenance; live service not re-read). So FIRST the NetworkOps lead redeploys the service from `26fd271f` (V33 path;
~90 s APP01 restart, tell peer sessions), THEN the Deploy op. Do not run it before that - it would downgrade PCs to V31.
There was NO V32 fleet rollout (V32 = KOR-204 only).

**Never:** run `tools/release-kor-ops-app-local.ps1` as-is - its /MIR excludes only `cli`, so it deletes `kor\` and
`push-exceptions.txt` on KOR-1001; copy without purge, keep `Kor.Operations.App.dll.config` (rollback
`_Publish\_Ops\App\rollback_20261126_182723`). Do not commit raw call transcripts (profanity, named colleagues): they
live in Ian's Desktop\PM Tools\Transcripts. The 9 Nov call with Jim IS the whole call (Teams: 15m 16s); "Workload
Meeting" in Teams is the real fortnightly meeting, not a call with Jim.

**Waiting on Jim:** R18 Monday sheet to each PM (on hold until he confirms); R24 budget hours from fee (no rate given);
R11 JM pin (replaced by his 9 Nov order unless he wants both); whether "drafters' priorities" means drafting managers
or individual drafters (both views are built).
**Data gaps (PMs, not code):** 48 of 63 prioritised jobs have no future Deltek deadline; 21 watchlist jobs no drafting
manager; newest workload meeting in the app 19 Oct (press + New Meeting first).
**Open, owed by this lane:** board rows 2415 and 2416 are still open, and steps 2-4, the money columns, Drafters and V33
have NO rows - open them with evidence and close them properly (read #140394 first). BD Director / pursuit-review drafts
(`OutlookDraft.Open`) still try in-process Outlook first: ~30 s on KOR-1001 (the report's `OpenHtml` goes pwsh first).
Ian asked whether more checks help when they are skipped; the answer given was that only refusing gates hold (commit
needs a board row; done/seen claims need cited evidence; a Deltek-column test; shorter sessions). Ian has NOT said yes
to raising them. Ian has revisions to the PM Tools work for the next session.
**Ian's PM Tools folder** `C:\Users\ilalonde\Desktop\PM Tools`: Teams transcript of the 9 Nov call (`Call with Jim
DesRoches (1).docx`, speaker-labelled), a fresh cold read of it (`Jim-2026-11-09-Teams-transcript-67-points.md`: 67 points,
all workload items matched to the build; items 33-55 are the detail catalogue / virtual drafter, not PM Tools), both
instruction extracts, the spec, Jim's guide PDF, and `Transcripts\` (all 8 Jim calls + 13 Mar, not in git).
`tools/transcribe_recordings.py` transcribes Teams .mp4s (faster-whisper; OneDrive must be running to copy them local).
**Review notes NOT fixed (minor, rows 3800-3808):** report's due window counts from today, not the meeting date;
`LoadFeeSplitSync` overwrites per WBS1 (safe today, fragile); OriginalFee keeps any non-X hourly billing; column
virtualization off (unmeasured on long lists); Demos card creates the share folder if missing; DeployCatalog's
description text still says V31.
**Parallel work:** board row 2417 (doing, Operations, 27 Nov) - another session is building an Inspections page and a
PM Tools card for it; read that row before touching PmToolsChooserWindow.

## STATE NOW (older) - the BD block below is from 4 Nov 12:15, Operations lead; the review findings of 5 Nov 13:22 are in their own section below this one.

**The BD block, 4 Nov:** Evidence was read between 09:24 and 09:43 on 4 Nov, read-only. Nothing was built or deployed.

**Read before acting today: the morning hour is wrong on Banff.** Today's hour (DirectorHour 18) and its draft to Islam
say Banff Centre (#1142) closes Thu 5 Nov. APC's public feed says it was amended 26 Oct 21:24 UTC and closes
2026-11-19 14:00; `opportunities.Opportunities` 41243 agrees. Peace River (#1163): questions to 2026-11-06 17:00, closes
2026-11-13 14:00, and an amendment was opened on APC at 2026-11-04 16:32 UTC. Query:
`https://purchasing.alberta.ca/api/opportunity/public/2026/6968` and `/6999`. Cause of the hour's date: not traced.

**Where BD stands (live reads):**
- Board: since 10:41 the open items below, plus every open line of project_bd_director_todo and
  project_bd_module_deferred_work (both read in full), are rows from 1570 (read `oversight.vw_Board`, Owner Operations). The
  board is the list now; this block does not repeat it.
- 4 Nov 11:30: Conor's brief on Bridgestar, Team, Ironclad is built (docs and Desktop\BD, not yet sent to him). Migration 382
  banked its people and facts, 383 corrected the Graham Chatwin link from filed email, 384 finished the pass. Follow-ups are
  rows 1630-1643. Filed email reads with KOR_FILESYNC_KORTRANSMITTALSDB. Bar from Ian: every brief ships McKinsey level, record
  124915. Decompose-to-brain is not sound: most of what it writes has no reader and nothing enforces it (row 1641).
- Git: nothing unpushed at 09:43. Newest commits on BD code on any branch: f08f764e V30, 22 Oct. Later: contracts
  (f4feedfa, 939209dc, 33f5cbad, 28 Oct).
- Worker: version 1.0.9790.1290 = built 21 Oct 21:30. V30's email-format fix (22 Oct) has never been deployed. Result: 11
  BDALERTS-* junk rows since 22 Oct, 10 undismissed. Deploying is Ian's word.
- APC sign-in DEAD: last good renewal 21 Oct 23:13, first refused 23:23 (`PortalSession.LastError` invalid_grant). Corrected
  10:37 4 Nov: renewals gave 30 minutes each up to a hard stop at 23:22:32, 10 hours after the 13:22:35 sign-in (one session
  observed), so "sign in once" cannot hold; a sign-in buys about 10 hours. ApcDocumentJob: Success=1 on all 1,962 runs since,
  with "APC sign-in needed" in Summary. Missing: Banff Addendum 1 (26 Oct), Peace River Addendum 1 and drawings (4 Nov 16:33
  UTC). Sign in: My Pursuits, More, Sign in to APC, as bdalerts@. Rows 1571, 1572, 1579. APP01's APCUSERNAME (contact@, per
  the 20-21 Oct notes; not re-read, guard needs Ian's "run it") is read by no code found: the name appears in no .cs, .json,
  .ps1 or .config, nor their git history.
- Morning hour: written every weekday, ids 11-18 for 26 Oct to 4 Nov. Emailed 06:05 to 30 Oct, 07:05 on 2, 3, 4 Nov, so the
  email has run an hour late since the zone change. Cause not checked. `DirectorHourMove` has 0 rows: no move ever recorded.
- Pipeline: 161 live, 0 without owner, 151 with no next action date, 5 tenders. `CrmActivities` since 22 Oct: 0.
  BdAsk: 39 open, 2 done, newest 21 Oct. BdMeeting: 1 row, the 9 Oct meeting. DirectorBrief: one week only, 2026-10-19.
- Scoring: 5 Brief decisions Pending, first due 2026-11-17 UTC.
- Screen opens since 22 Oct: Ian 29, unnamed 11, Conor 4 (last today 07:54), Rory 3, Islam 1. Omar, Jim, JM: 0.
- Other: SamGov 401 on the 07:00 run. Three jobs failed once in 7 days (KorPursuitDeltekSync and
  CanonicalOrgKorProjectSignalRefresh 2 Nov, LiveOppDetailEnrichment 30 Oct).
- AR on inactive projects: $816,243 today (ImpactSnapshot ArInactive); total owed $2,228,254.

**OPEN items in the records, checked 4 Nov:**
- Closed: Leduc submission recorded (#1112 Stage 3, SubmittedFileId 18, 13 files). Residue: opportunities 39322 and 39332
  still carry WonLostOutcome 3 (No Bid) with Status 5, and #1112 hangs off dismissed row 39322, not live 39332.
- Closed: doctrine cards awaiting Accept/Reject (BD 184 accepted, 30 retired, none proposed). Worker waiting on GovCanada
  (later deploys went out).
- Still open, read live: tier-4 rows 76; pursuits 860, 930, 973, 1003, 1033 Lost with reason "Fee proposal accepted"; claim
  22760 not retired or reviewed; Making Things Happen not in knowledge.Source; no NBC 2020 source; no weekly M: sweep job and
  newest claim 18 Oct; contracts page 2 not built (only a comment names it); held duplicates K173-00 and Whitehorse.
- Still open, nothing recorded to close them: EGBC template markups, fee-review thresholds, inactive-AR decision, standard
  KOR proposal plan, live sweep write paths (no sweep script in tools/), engineer review of the course.
- NOT VERIFIED: the email to the six BD people. Outlook would not attach (0x800401E3) and I did not launch it. KorEmailIndex
  holds 0 of Ian's mail since 20 Oct, so finding none proves nothing. Ian's Sent Items settle it.
- Not checked: Rory's app log (needs a run on his PC); EmailFiler disabled list; restyle dark mode. Drafter's, not checked:
  Bluebeam shape reader, Omar v6, Sheets tab release, spellcheck dictionary.

**The uncommitted Kor.Operations.Framework work is not BD's.** It is G5 row 1474 (context cliff), by a helper of the
FrameWork Design lead, session d0313f99. 12 of 12 changed files match its patch list (scratchpad g5\ops-g5-code.patch, 21:52
on 3 Nov) and Framework docs/HANDOVER.md item 2 claims it. Settings hooks are in stash@{0}. Leave all of it.

**Closed by Ian 4 Nov 12:15, resume MONDAY 9 Nov. Read before saying anything:**
- Ian's verdict: "We build things and then I come back and you tell me most of them aren't turned on or they're broken."
  Done means its user sees it working on the real screen (record 124933). Do not pitch a build; he has not said go on any.
- Research must decompose, dedupe and update records every time; Ian: "fundamental". The pipeline ALREADY EXISTS and was
  read 4 Nov: IntelPersistenceService.PersistAsync, entered by `BdQueueDrainIngest --kind orgs --dir <folder>` with
  refresh-org-<id>.json. Not yet run this way. Not read: CanonicalSchemaExtractor's file format, BdResearchImport.
- Proposed Monday order, waiting for Ian's go: (1) Bridgestar through the pipeline, retire 384's hand rows, look at the org
  screen, then Stretch, Turpin, Ironclad, Team (row 1644). (2) Retired-row bug, needs his deploy word (1645). (3) Facts and
  relationships into the pipeline and the screen, needs an app release (1641). (4) The check that a brief cannot finish
  without this (1641). Until (1) is done, do not run research on those 5 orgs: migration 384's keys would duplicate.
- Conor's brief: `Desktop\BD\KOR-Okanagan-Brief-Bridgestar-Team-Ironclad-2026-11-04-web.pdf`, NOT sent as far as this session
  knows. Its first plan dates are 6 and 13 Nov, so check and move them if it went late.
- Filed email reads with KOR_FILESYNC_KORTRANSMITTALSDB. Commits fb8a76fd, 53e53c2e, fbfff2f8 and this one are local, unpushed.

**Dates that will not wait for Monday, each Ian's or a person's:** Peace River questions close Fri 6 Nov 17:00 (row 1570); APC
sign-in to fetch its addendum and drawings (1571). On Monday first check both, and whether the Banff draft to Islam went.

**Then, in order:** Worker deploy word (1573); trace the hour's Banff date, the 07:05 email (1580, 1581); class check on jobs that
report success doing nothing (1579). The full list is the board, Owner Operations.

**Dates ahead:** 13 Nov Peace River; 17 Nov first brief scoring; 19 Nov Banff; 21 Nov E&O and GL policies expire (COI read 14 Oct).

**Memory read for this block:** 321 of 684 lane rows in full (320 live + retired project_bchousing_source_2026_10_16); every
line of the list judged; 363 left unread as not BD. Treat the to-do note project_bd_director_todo as history: it still says
Banff closes 5 Nov.

## Review findings before the G5/G6 push, 5 Nov 2026 (record, moved out of STATE NOW so the start page holds it whole)

**Review findings before the G5/G6 push, each checked 5 Nov by reading HEAD ("this commit" = c986c4ac, Framework's fixes 55b8399 and eec2b3a; c986c4ac's non-blocking notes, row 532, are fixed by the commit after it).**

| Row | Commit reviewed | Outcome |
|---|---|---|
| 509 | fb8a76fd | Brief wording and "Strong" answered by 53e53c2e. Idempotent claim, key contract, duplicate check, stray comment and matcher fixed in this commit. **Stands:** 68987 registry risk until a Worker with the new matcher deploys; no before report to diff |
| 510 | 53e53c2e | Fixed in this commit: Turpin searched, brief, PDF and 383's header say what was searched |
| 511 | fbfff2f8 | Stated in 384's header in this commit. **Stands live:** keys, work names, signal type, email source, 3 narrative sentences: all need a data change, for row 1644 |
| 512 | 466ad294 | Answered by 77ae5a0a |
| 514 | 40b8a27a | Allow-list, pathspec, redirect, --output answered by 6fee89a9 to 06641e6d; enroll tolerance by 2bc56dec. Tail widening, cliff count, wiring tests, RESUME docs fixed in this commit |
| 515-520 | 6fee89a9, 10f1e02d, 49cde197, 2bc56dec, 4f888e1c, 57bdce1d | Answered by 06641e6d (HasShellEscape, PlainPath, parsed-verb test, refused cases) |
| 521 | b1c63044 | Answered by 8468a7de to 67c527f0; the no-refusal claim narrowed in this commit and Framework 55b8399 |
| 522 | f5142002 | Answered by 67c527f0 |
| 523 | 8468a7de | DB wait answered by 91401c71. Timeout log, old temp files, comment, slow-reading tests fixed in this commit |
| 524 | 91401c71 | Answered by 67c527f0 and 791a5036 |
| 525 | 67c527f0 | Answered by 791a5036 |
| 526 (Framework) | 4d83c8a0 | Answered by b42ea63 |
| 529 (Framework) | ed742792 | Whitespace answered by 5b415cd; kor-missing crash and stash names fixed in 55b8399 |
| 530 (Framework) | 3a8db8ec | Fixed in 55b8399 |

The migrations 382-384 are live and were not re-run; only their headers and one comment changed. BcRegistryProvider's matcher takes effect only at a Worker deploy, which is Ian's word.
BdIntegrityCheck after the fact, 5 Nov 13:19: Errors 1 (dismissed_opportunity_has_engagement, Leduc 39322, the residue on row 1584), Warnings 39. The orgs these migrations touched appear once, as the known 68987/70567 pair. No before report exists, so this is not a diff.
Conor's brief: the HTML, the docs PDF and the Desktop\BD PDF were rebuilt 5 Nov 13:20 with the narrowed history sentence; the three copies agree and it was not sent.

## STATE at 2 Nov 2026 20:55 BCDT (history), written by the Framework lead.

**The Operations lead has not run a session under this handover yet.** At its first close it replaces this block
with its own state. Until then, these are the verified facts (20:55):
- **Git:** everything up to this handover commit was pushed (origin/develop f716a752 at 20:55). Read
  `git status -sb` for now - this line cannot describe its own commit.
- **Board:** Owner `Operations` has 0 open rows. When Ian asks for a change or an addition, FIRST add it as a row
  (What = the goal, DoneWhen = the finish line, Budget = time / runs / what it may read - the board refuses a row
  without a Budget), then work it, then close it with its evidence. Your rows show at every session start.
- **Memory:** in the database, lane "Operations" (562 notes; the BD section is the memory `index-bd` -
  `python -I "C:\VIsual Studio Projects\Framework\tools\kor_brain.py" show --lane Operations --name index-bd`).
  Write new memory with kor_brain (`.claude/CLAUDE.md` says how); the file memory folder is a frozen fallback.
- **Before any push:** every commit needs a fresh-session review -
  `python -I "C:\VIsual Studio Projects\Framework\tools\kor_review.py" review` (about $0.3-0.6 each); fix what it
  finds. The pre-push hook refuses an unreviewed commit. GitHub pushes stay Ian's (question 4 below); he has had the
  Framework lead push for him - commit, get the review, and leave the push to the Framework lead or Ian.
- **BD:** never the Anthropic API (a guard refuses it in the Director / Knowledge / CLI code and in Codex briefs).
  Deploying the BD app to APP01 is Ian's call.

Facts from enrollment, 16:01 (history):

- **Scope:** BD (BD Director, opportunities, research, dossiers), Finance (financials engine, Deltek data), the
  Operations app core (FileSync, email filing, transmittals, WPF), the MCP server (`Kor.Operations.Mcp`), contracts.
- **Moved out on 2 Nov:** the Virtual Drafter product (start in `KOR.Drafter`), NetworkOps + IT (start in
  `NetworkOps`), JoeBrain, IanBrain, Contract Radar, Deltek deadlines (each its own folder). Their code may still be
  in this repo; their plans and memory are not here.
- **Git, read 16:00:** branch `develop`, 3 commits ahead of `origin/develop` and NOT pushed: 55256aef (13:32),
  655e0454 (14:54), 88dd6483 (14:58) - path repoints and the hook ledger path from the 2 Nov folder moves.
  `origin` is GitHub, so pushing them is Ian's call. 9 untracked entries under `docs/` (Codex audits and
  `docs/agent-platform/`), not yet owned by anyone.
- **Board:** no rows with Owner `Operations` yet (`SELECT Owner, State, COUNT(*) FROM oversight.Commitment GROUP BY
  Owner, State`, 16:00). Rows owned by `operations-e4` are Halifax / Drafter work done in this code: the Virtual
  Drafter lead's, not yours.
- **Framework:** enrolled 2 Nov - start routine in `.claude/CLAUDE.md`, the guard hooks in `.claude/settings.json`,
  this handover. Framework pieces still to come (goal/done-when/budget, review before merge, stage gates,
  scorecard, work through the board) arrive from the Framework lead (`C:\VIsual Studio Projects\Framework`).

## Five questions to answer before any work
1. Where do things stand (the STATE NOW block, the board, the unpushed commits)?
2. What is next, in order?
3. Three traps (start with: this checkout is shared with the NetworkOps and Drafter leads - commit only your own
   paths and read the push range; `MEMORY.md` is shared - never trim it; never the Anthropic API - everything
   in-session).
4. Who owns what (you: BD, Finance, app core, MCP, contracts; NetworkOps/IT lead; Virtual Drafter lead; Framework
   lead; Codex: bounded tasks from a lead only; Ian: pushes to GitHub and live-system changes)?
5. What must you not touch (other leads' paths and commits; the Drafter's confidential product beyond its code
   here; live systems, migrations and GitHub pushes without Ian's yes)?

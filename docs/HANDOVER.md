# Operations - HANDOVER

## STATE NOW - V34 is on 27 PCs (read back 14:34); 5 reachable PCs wait for Ian's word - 29 Nov 14:36 (session b29f5df2, Operations lead). Read first.

READ THE TWO UPDATE PARAGRAPHS FIRST: they are newer than the rest of this block, which was written at 14:09. In the
"Next, in order" list below, steps 1-4 are now all done except the five PCs named in the 14:35 update; step 5 (close row
2444) waits for Ian's word on those five. The guide v2 can now go to Jim: KOR-204 is on V34. The 27 are the PCs with the
app and an agent, other than KOR-1001 (Ian's own, which has the app and is still on its 28 Nov copy).

Every fact here was read in this session on 29 Nov between 13:49 and 14:09 (git, board, live DB, the share, APP01), or cites
its commit or record. The 28 Nov block this replaces is in git history (c17be6f6).

**Update 29 Nov 14:21 (same session):** steps 1 and 2 below are DONE; steps 3 and 4 wait. At 14:19 framework-15 pushed
17 Framework commits (7 files, all under Kor.Operations.Framework* or docs/codex); local develop was fast-forwarded to
4780d768 before this was written.

**Update 29 Nov 16:52 (same session): two new asks from Jim (by text, through Ian), both built.**
- Row 8516, Drafting Mgr column beside PM in the "Due in the next N weeks" list: `bebbe464` on origin/develop (review
  4021, PM Tools tests 190 of 190), copied into Ian's install 16:31 on his "2 yes" (through the Framework coordinator;
  rollback `_Publish\_Ops\App\rollback_20261129_163103`). KOR-1001 is therefore one change ahead of the fleet under the
  same 2026.11.29.1 stamp. Ian has not said he has looked. Closes with the next app release (V35).
- Row 8517, Friday reminder email: job WorkloadFridayReminder, `6b8ce89f` on origin/develop (review 4027, FileSync tests
  75 of 75), built by a worktree helper and checked by the lead. Ian applied `db/KorTransmittals/014` as sa and typed
  "deploy filesync": FileSync 1.0.13+6b8ce89f is live on APP01 since 16:49 (0 ERR/FTL after restart; rollback
  `_Publish\_Ops\FileSync\20261129_140708`). One manual SHADOW run at 16:50 (trigger 26, run 44515) read back: would
  send 1 email from jdesroches@ to 16 people, the PMs and drafting managers of 61 hot-list jobs, 0 left out; the log shows
  1 WOULD SEND line and 0 sent. **LIVE since 16:53** on Ian's typed "go live" (Mode Live in FileSync.Jobs, read back;
  set with the Command Center's own statement). The first send is Friday 4 Dec 07:00 - READ THAT RUN BACK
  (FileSync.JobRuns and the service log). SEND-AS TESTED 16:55 on Ian's choice: one test email sent from
  jdesroches@ to Ian alone with the service's own Graph app, in place on APP01 (netops action 12424): Graph answered 202
  Accepted, and the app's token carries the Mail.Send role. Not checked: that it reached Ian's inbox (his to say). Before
  the test, read 16:53: the
  service is configured to send from two other mailboxes (app-admin@ for ConcreteTestReports, ilalonde@ for the report
  moves), and no "Sent From=" line survives in the logs on APP01, so there is no proof either way for jdesroches@ until
  a real send or an Exchange read (Test-ApplicationAccessPolicy for the FileSync Graph app).
- Row 2462 is WIDER than its first text (now on the row, record #141727): the staff directory marks about 40 terminated
  Deltek employees active; the right test is EMCompany.Status = 'A'. My 14:2x line that no leaver sat among the 64 was
  wrong. Row 2445 corrected: only one Monday emailer runs. Row 8519 (new): seven private SendMail copies in FileSync.
- Ian 29 Nov: questions go to the Framework coordinator (framework-15) first; to Ian directly only for what needs his
  hands or when he is talking in this window.

**Update 29 Nov 16:10 (same session): THE V34 RELEASE IS CLOSED.** Ian typed "leave them" (#141710) for KOR-302N,
BOARDROOM, KOR-BK01 and KOR-PERFORM2; row 2444 is done on the board (read back 16:10). 28 PCs are on V34. What is left
is on rows, not here: row 8515 (see the report-move job append on its first run on the new FileSync build, expected
about 1 Dec - read 16:10: it has not run since the 14:20 restart, the November list still has 204 lines and 1 header;
and KOR-101's missing Inspections setting), row 2462 (report email to a leaver, deeper than its text - #141702), then
2445, 2446, 2449, 2431. The "Still waiting for Ian's word" lines in the updates below are answered by this one.

**Update 29 Nov 14:46 (same session): KOR-1001 is on V34 too**, on Ian's typed "update my PC": V34.zip (hash checked)
extracted to `_Publish\_Ops\App\stage_20261129_144604` and copied over C:\KOR-Operations with no purge; exe 2026.11.29.1,
dll hash equal to the staged build; kor\, cli\ and push-exceptions.txt still there; the installed dll.config kept, 6 of 6
connection names present; rollback `_Publish\_Ops\App\rollback_20261129_144604`. Not launched after the copy. So 28 PCs
are on V34. No server has it: the 27 fleet targets were all kind Workstation in the NetworkOps fleet reading, and none of
KOR-APP01, KOR-DC01, KOR-FS01, KOR-MESH01, KOR-RDS01 or KOR-BK01 was sent the op. Still waiting for Ian's word: KOR-302N,
BOARDROOM, KOR-BK01, KOR-PERFORM2.

**Update 29 Nov 14:35 (same session): V34 is on 27 of 27 PCs that had the app and an agent connected.** Ian 14:2x:
"Everyone gets V34" (#141704). Step 3 below is DONE: the NetworkOps lead redeployed the service at 14:26 from e14dbf36
(row 8514 closed by them; I read the live Core.dll and the service's own GET /api/deploy/ops: V34.zip, app 2026.11.29.1).
Step 4 is DONE for those 27: one PC first (KOR-204, action 12369, 18 s, 2026.11.27.1 -> 2026.11.29.1), then the other 26
(actions 12371-12396, all Done by 14:34). Read back by me at 14:34 through netops run: 27 of 27 exe 2026.11.29.1, 27 of
27 dll sha256 32D32A94...5222F46 (the staged build), 27 of 27 with 1,519 files. The route, with no app window: POST
/api/deploy/run on the service with a `netops token` bearer and the certificate pinned as the CLI pins it (scratchpad
Invoke-V34Deploy.ps1; pass the device list as an array - a comma string is refused as one unknown name).
NOT on V34, each waiting for Ian's word: KOR-1001 (his PC; the op replaces C:\KOR-Operations, where kor\ lives - do it
by the local no-purge copy), KOR-302N (protected, not read), BOARDROOM, KOR-BK01, KOR-PERFORM2 (no app installed).
No agent connected, not reachable: KOR-100, KOR-1000, KOR-315, KOR-EDMONTON-01, KOR-LAPTOP01, KOR-SPARE100.
Found: KOR-101 has no machine-level KOR_DB_USER (26 of 27 have it), so the Inspections card may not read there - not
tried on screen. The op closes Outlook and does not reopen it. Row 2444 is still OPEN until Ian rules on the five above.

**Ian's go, 29 Nov:** "PUBLISH V34 ... This is my go for the release and for the app package going out", with "Stop and ask
me before the fleet deploy step - I will confirm who gets it", then "Look at all of this and then VERIFY it ALL. No
SHORTCUTS", "Especially the Board entries", "There is staleness that I need removed".

**Done, with proof:**
- V34.zip is on `\\KOR-FS01\Library\11 IT\_Applications\Newerforma\New`, SHA256
  3FD41917D542C9E1AFC2133C5B294F48E66227B1B455BBD4BF60AE8897A4273E (read back on the share), provenance beside it, V33.zip
  kept as rollback. App 2026.11.29.1. Built from develop `e14dbf36` in the clean worktree `_Publish\_Ops\src-V34`; logs
  `_Publish\_Ops\v34-stage.log`, `v34-ship.log`. Staged exe launched to Home in 6 s.
- develop = origin/develop = `e14dbf36` (0 ahead, `git status` 0 lines at 14:09). Two commits by this session, reviews
  4001 and 4002 approve: `7bdccbf5` guide v2, `e14dbf36` version stamps (AssemblyInfo, migrate-to-korops $PkgGen 34 /
  $AppVersion, DeployCatalog V34.zip and its Explain text, which had described V31).
- Reviews: 90 of 90 commits 26fd271f..7a33dd0e carry an approve in oversight.Review. Tests: PM Tools filter 188 of 188,
  NetworkOps Deploy filter 15 of 15, FileSync.Service.Tests 56 of 56.
- Rows 2433-2442 each verified against the code at e14dbf36 (file and line in the close script named in step 1, and in brain record v34-rows-2433-2442-verified-29-nov). Migration 013 is
  live: CK_WorkloadMeetingProjects_Priority is the one CHECK on dbo.WorkloadMeetingProjects (definition not readable by
  the app login). V34 runs without 013 too; the note on an unprioritised job is then disabled.
- Guide: `docs/KOR-Workload-Meeting-Guide-2026-11-27-v2.*` (the Underwater / "10% of fee" row is gone, the 26 Nov
  numbers and "last meeting 19 October" are gone, V34's columns are named; one page). Copy on Ian's Desktop\PM Tools; the
  old PDF kept beside it as `.old-27Nov1048.pdf`. It describes V34, so it goes to Jim only once KOR-204 has V34.
- NetworkOps board row 8514 asks its lead to redeploy the service from e14dbf36.

**Next, in order (1 and 2 done):**
1. DONE 14:19 - rows 2433-2442 and 1981 are closed on the board (read back done). Per-row evidence: record #141697
   (v34-rows-2433-2442-verified-29-nov). kor whole refused the close twice in the turn that opened the flagged items
   and passed it in the next turn, once each key had its OPENED / NOT CHECKED line in the reply (GuardRefusal
   12412-12416, judged by framework-15).
2. DONE 14:20 - FileSync redeployed (N4, 652a9995) on Ian's typed "deploy FileSync". Live exe on APP01 is
   1.0.12+e14dbf36 (was +e769f92d, the 30 Sep build); stopped in 2 s, 8 files copied, service RUNNING, heartbeat
   StartedAt 14:20:40, 0 ERR/FTL lines in the 28 log lines after the restart. Log:
   `_Publish\_Ops\v34-filesync-deploy.log`. Rollback: `_Publish\_Ops\FileSync\20260930_154929`. Runbook: record
   reference_filesync_deploy_runbook. Not checked: the next MoveReportsToEor run appending to the month's CSV.
3. **NetworkOps service redeploy** (their lead, row 8514). Read 14:05: the live service's Core.dll (12 Nov 15:09) still
   names V31.zip and carries $PkgGen 31. No NetworkOps session was running at 14:05. NEVER run the Deploy op before
   this: it would put PCs on V31.
4. **Fleet deploy: STOP and ask Ian who gets it.** Then Command Center > Deploy, "Migrate / update to KOR Operations".
   Proof owed: FileVersion 2026.11.29.1 read back from a PC other than KOR-1001, X of Y reachable (row 2444's DoneWhen
   says 2026.11.30.x - written for a Monday release; the stamp is 2026.11.29.1).
5. Close row 2444 when 2-4 are read back. Then 2445, 2446, 2449.

**Open faults:**
- Row 2462 is NOT fixed in V34. Read at e14dbf36: WorkloadMeetingReport.EmailsByName maps every directory row with a
  mailbox, active first. Deeper than the row says: BdStaffDirectorySyncJob upserts today's active Deltek staff as
  active and nothing ever marks a person who left inactive (0 code paths; only migration 359 did). Live 29 Nov: 64 of 64
  deltek:emmain rows were re-upserted at 05:15 today, so none is a leaver today; 6 rows are inactive (4
  firstname-match, 2 ian-verified) and 1 of them has a name no active row shares. The fix is two parts: the app filters
  IsActive (an app release), and the Worker sync deactivates emmain rows missing from the active read (a Worker deploy).
- KOR-1001's own install is still the 28 Nov 12:42 copy of 3b020e9f (FileVersion 2026.11.27.1), not V34.zip.
- Not on a row: the notes-save race at New Meeting (review 3842 MINOR); no UI test for OpenExportedWorkbook, ExportMeeting
  or the scroll restore; 38 inline UseShellExecute sites in 33 app files not folded into ShellOpen.Path; whitespace-only
  notes already live; Architecture tests not re-run (#140514); whether every fleet PC has KOR_DB_USER/PASSWORD for
  KorInspections (the Inspections card needs it - check on the first PC that gets V34); the SQL side of 013 untested
  (LocalDB blocked on this PC); the Demos folder has two empty subfolders; the spec's section 4 Status column still shows
  pre-build NO/PART (carried from the 28 Nov block, not re-read 29 Nov).
- Row 2443 (Monday auto-send) stays BLOCKED on Ian's hold: read at e14dbf36, the report's only caller is the "Email the
  report" button. Row 2431 still open (Ian's call, 28 Nov).

**Board, Operations (read 14:09):** 51 open, 30 blocked, 0 doing.
**Data facts (records):** 26 of the 62 jobs prioritised on 27 Nov are off the Deltek hot list (#140506). The 27 Nov
review call, every item: `docs/KOR-PMTools-Redesign-Spec-2026-11-26-sources/Jim-2026-11-27-Review-Call-Items.md`.
**Who else:** framework-15 (Framework coordinator), idle at 14:05. No NetworkOps or Inspections session listed.
**Traps:** a PowerShell helper named H runs Get-History (alias); an oq.py -i path must be literal, not a variable, or the
budget guard cannot read it; the local install keeps the old dll.config - diff it for new connection names (#140517);
never run `tools/release-kor-ops-app-local.ps1` as-is (its /MIR deletes `kor\` and push-exceptions.txt); raw call
transcripts stay out of git; a relayed "Ian says" is not Ian's word (#132627).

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

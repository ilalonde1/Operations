# CODEX Signals noise: news releases and APC alert emails out of the Opportunities list (board: Signals noise, Ian 6 Dec)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Operations lead, session 217fc379, 6 Dec 2026). Every statement below is a claim; check it.

## Why (measured 6 Dec 13:0x in KorOpportunitiesDb)
Ian, looking at Opportunities > Signals: "why is there Nighttime Lane Closures notification in my signal list for STRUCTURAL
ENGINEERING????? What else is included????" Signals shows Kind Application OR Other (OpportunityHubSelection.cs:53). Two
sources carry the bd.kind mapping "other" (OpportunitySourceMappings, migration 337_OpportunityHubSourceKinds.sql), so every
item they produce lands in Signals:
- **BCGovNewsRss** (SourceType Rss=3): 82 undismissed rows - every BC Government news release: lane closures, ministers'
  statements, cabinet swearing-in, PST, vaccinations, fisheries ... and a minority of real capital-project announcements
  (new schools starting construction, Burnaby Hospital redevelopment, Lantzville long-term care, Agassiz-Rosedale Bridge).
- **BdAlertsMailbox** (SourceType GraphEmail=5): 36 undismissed rows - APC's own emails filed as opportunities: "APC -
  Notification of New Postings for ... - <date>" digests, "APC Opportunity AB-2026-06999 Closed", "Upcoming Enhancements to
  E-submission in APC". The postings these announce already arrive through the APC scraper. (Board row 1573 knows the junk.)
KOR is a structural engineering firm: road, utility, bridge-only and non-building items never belong in a lead list
(StructuralRelevanceGate.cs exists for this).

## Hard rules
- Rule-based only (keyword/regex tables, the existing StructuralRelevanceGate). No LLM, no external AI service.
- Extend existing code; search first (StructuralRelevanceGate, the Rss provider, the GraphEmail/BD alerts provider, migration 337,
  IngestionService). No parallel paths.
- Never write to a live database. A schema or data change is a numbered migration in Kor.Opportunities.Data/Schema (list the
  folder, take the next number; do not run it) or a CLI verb the lead runs.

## Build
1. **BC Gov news at intake:** an item from BCGovNewsRss becomes an opportunity only if it announces a building capital project
   (construction start, new/expanded/replacement school, hospital, care home, housing, community/recreation centre, post-
   secondary building, courthouse ... ) AND passes StructuralRelevanceGate. Statements, traffic/lane/road notices, policy, health
   advice, appointments, funding programmes without a building are refused. Bridge-only and highway items are refused (no road
   work). Put the rule where the gate already runs for this source; test it on the 82 real titles (save them as a fixture with
   their summaries from the DB rows' description - the lead supplies none: read them from the saved feed if the repo has one,
   else build the fixture from the titles in this brief's table below and say so).
2. **BD alerts mailbox:** an APC digest ("Notification of New Postings"), an "Opportunity <id> Closed" notice and an APC
   newsletter ("Upcoming Enhancements ...") never become opportunities. Keep whatever the mailbox does that is real (find out
   what else it ingests and say so in the response).
3. **Existing rows:** a CLI verb on the Worker, `signals-cleanup --db <conn> [--apply]`, that applies rules 1 and 2 to the
   existing undismissed rows of these two sources: dry run by default (prints each row it would dismiss and each it keeps, and
   the counts), `--apply` sets DismissedAtUtc, DismissedBy 'signals-cleanup', DismissedReason naming the rule. Reversible by
   clearing those three fields; never deletes.

## Titles seen on 6 Dec (BCGovNewsRss, newest first; keep = capital building project)
Nighttime lane closures, delays expected on Coquitlam River Bridge | Attorney general's statement on Supreme Court of Canada
decision in English Montreal ... | SOGI 123 material removed from government resources ... | New cabinet sworn in ... |
Shelter spaces opening for people in need during winter weather | Traffic-pattern change planned for Highway 11 at Highway 1 |
23 new, improved schools opening in B.C., including two in Richmond | Beginning construction on new Red Rock Inspection Station |
Langley Launcher arrives home as SkyTrain project advances | Construction starting on long-term care home in Lantzville | New
urgent and primary care centre coming to Sooke | Moving forward on renewed plan to redevelop Burnaby Hospital | Advancing
treatment for children with rare genetic diseases | Province, Surrey advance planning for museum honouring Canadians of South
Asian heritage | Starting construction on new Pitt Meadows Secondary school | Upgrading Agassiz-Rosedale Bridge ... | Improving
health care for people in Surrey | B.C. pauses PST expansion ... | Construction begins on new Peardonville Road crossing of
Highway 1 | Province names SkyTrain extension ... | Advancing patient care with 3D-printed splints | Building wildfire
resilience throughout B.C. | Powering Metro Vancouver's first net-zero-emission school | Minister's statement on returning to
school | Access zones in place ... | Beginning construction on mental-health, substance-use treatment facility in Surrey |
Expanding skilled-trades training seats ... | Opening new shelter with supports in Kamloops | Marking 250 school capital
projects ... | Opening more child care spaces in schools | Upgrading spaces for post-secondary students in Burnaby | Building a
stronger tourism economy in northern B.C. | ... (82 in all; the lead's dry run will list every one).

## How
Worktree `C:\VIsual Studio Projects\_Publish\_Ops\src-V36`, branch signals-noise (off origin/develop c9754b41). Do not commit:
the lead commits. Tests in Kor.Opportunities.Data.Tests (and App tests only if a view changes). Run unpiped:
`dotnet test Kor.Opportunities.Data.Tests`; `dotnet build Kor.Opportunities.Worker`; `... Worker.dll signals-cleanup --help`. No
database, push or deploy. Write docs/codex/CODEX-SIGNALS-NOISE-RESPONSE.md: what changed (file:line), the rules as written, which
of the titles above each rule keeps and refuses (a table), tests and counts, and anything not done. Claim nothing you did not run.

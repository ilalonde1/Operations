# CODEX DCC decision fields: every DCC posting carries what a BD person decides on, and DCC's awards are loaded (board row 9663)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Operations lead, session 217fc379, 5 Dec 2026). Every statement below is a claim; check it.

## Why (measured 5 Dec 2026 in KorOpportunitiesDb)
The pipeline ingests every Defence Construction Canada posting from MERX (OpportunitySource.MerxDcc = 19, keys `MERXDCC-*`,
113 rows, 53 open). For all 53 open rows EstimatedValue, ProjectProvince and Discipline are empty; none is marked consultant
vs contractor; `opportunities.OpportunityAwards` holds 0 DCC awards; the posting description is read by the detail extractor
(LiveOppDetailEnrichmentJob uses `result.Description` only to classify) but never stored; for advance procurement notices (APN)
the date held as SubmissionDeadlineUtc is the notice-expiry date, not a bid closing. BD staff need: how big, where, delivery
model, security level, can a structural consultant bid alone or must it join a team, and who wins DCC work.

## Hard rules
- Rule-based parsing only (regex, keyword tables). No LLM and no external AI service anywhere in this change.
- Extend the existing code; no parallel paths. Search before adding any type.
- Never write to a live database. Schema = a new numbered migration in `Kor.Opportunities.Data/Schema/` (list it, take the next
  number, do not run it).
- Every behaviour has a unit test on a saved real fixture in `Kor.Opportunities.Data.Tests` (beside
  MerxDccLiveDetailExtractorTests.cs). Plain `curl https://www.merx.com/public/solicitations/<id>/abstract` returns 200
  (checked 5 Dec), and `tools/MerxProbe` dumps pages.

## Build, in order
1. **APN dates.** `MerxDccScraper.ParseMerxClosingDate` and the extractor: for APNs keep the notice expiry separately (shown as
   "notice expires") and parse "Anticipated Posting" ("February 2027", "Winter 2027", "Q4 2026/27") into an anticipated-posting
   field.
2. **Keep the description** (cleaned with `PostingText`) on the opportunity - an existing column if one fits, else the migration.
3. **Parse** (LiveDetailResult fields, fill-only UPDATEs in `LiveOppDetailEnrichmentJob.PersistAsync`, its existing style):
   EstimatedValue CAD ("Approximate Estimate: $168 million", "$19M", "$180M - $220M" store low and keep the range text,
   "$12.5M", "$500,000"; never guess); ProjectProvince from MERX regions (`.sol-region-item`, already scraped) and a tested
   base-name table (Edmonton/Cold Lake/Wainwright/Suffield AB; Borden/Trenton/Kingston/Petawawa/Ottawa/Uplands/North Bay ON;
   Gagetown NB; Yellowknife NT; Whitehorse YT; Esquimalt/Comox/Chilliwack BC; Valcartier/Bagotville/St-Jean/Montreal QC; Moose
   Jaw/Dundurn SK; Winnipeg/Shilo MB; Goose Bay/Gander NL; Halifax/Greenwood NS); delivery model (MDB/design-build, construction
   management, construction, standing offer, source list incl. QRT, consultant services, RFEOI step); security level (DOS, FSC
   Secret/Protected, Reliability, none); and Route for a structural consultant: ConsultantDirect (consultant/A&E/engineering
   standing offer or source list), JoinDesignBuildTeam (MDB), ViaContractor (construction, CM), NotApplicable (construction
   source lists, maintenance services).
4. **Backfill.** A one-off verb that re-runs extraction on every `MERXDCC-%` row regardless of DetailEnrichedAtUtc and deadline
   (`TargetsSql` ~line 150 keeps its filters for the nightly job), taking the connection string as an argument.
5. **DCC awards.** A fourth award scraper on the pattern of AlbertaPurchasingAwardsScraper / BcBidAwardsScraper /
   BidsAndTendersAwardsScraper, into OpportunityAwards via SqlOpportunityAwardStore and CanonicalOrgResolver, for DCC's "Recently
   Awarded Contracts" PDF (linked from https://www.dcc-cdc.gc.ca/industry/contract-activity; on 5 Dec
   https://dccmft.dcc-cdc.gc.ca/?u=contracts_public&p=public&path=/Recently_Awarded_Contracts.pdf, 117 contracts 5 Nov-4 Dec
   2026; page 1's table extracts scrambled - test on a saved copy). Idempotent on contract number.
6. **The view.** In `Kor.Operations.App/Opportunities/` add a "DCC hit list" filter on the existing list (not a new window):
   open DCC rows, Route != NotApplicable, sorted by Route then value descending, showing value, province, model, security,
   anticipated posting / closing, contact.

## Answer key (from each MERX posting, 5 Dec; parser tests must cover these)
GA260034_87465 Gagetown HQ ~$100M NB MDB live RFP closes 2027-01-22 DOS JoinDesignBuildTeam | CN88357 Edmonton office $19M AB MDB
Feb 2027 DOS JoinDesignBuildTeam | APN_MPYK0033 Yellowknife ~$40M NT MDB DOS JoinDesignBuildTeam | HQ04022 Petersville ~$11M NB
MDB DOS JoinDesignBuildTeam | APN_WA255006 Uplands ~$17M ON MDB FSC Secret JoinDesignBuildTeam | APN_OT261001 Ottawa hangar
$180-220M ON MDB FSC Secret JoinDesignBuildTeam | APN_88280 Borden $168M ON construction 2-step DOS ViaContractor | TRS18081
Trenton $12.5M ON construction DOS ViaContractor | HQ0683C1 Valcartier $38M QC construction DOS ViaContractor | APN__NPYKCM01
Whitehorse ~$50M YT CM DOS ViaContractor | BA900544 Bagotville $105M QC CM DOS ViaContractor | SNML2629 architectural SOA
$500k/yr QC standing offer DOS ConsultantDirect | WRO26SO1 geotechnical SOA $3M AB/SK/MB ConsultantDirect | APN_ER26BD
point-cloud surveys national source list ConsultantDirect. The 37 open titles with "Source List" or "QRT": NotApplicable.

## How
Worktree `C:\VIsual Studio Projects\Operations-dcc-9663`, branch `dcc-9663` off origin/develop. Commit with plain `git commit`
in small commits; never `--no-verify`, write-tree/commit-tree/update-ref or `-c core.hooksPath`. Build and test unpiped (or
`set -o pipefail`): `dotnet test Kor.Opportunities.Data.Tests` and `dotnet test --filter "Speed!=Slow"`, both green. No push,
no install, no deploy. Write `docs/codex/CODEX-DCC-DECISION-FIELDS-RESPONSE.md`: each commit (sha, one line), tests added and
both runs' exact commands and counts, the migration file, the backfill verb and how to point it at a database, and anything not
done and why. Claim nothing you did not run.

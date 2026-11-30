/*
    KorOpportunitiesDb 387: Orion Construction, corrections from the claim-by-claim verification (board row 8959; Ian 30 Nov
    2026: "I need a verified / honed ACCURATE dossier and intel"). The ledger of every claim and its source is
    docs/dossiers/orion-construction-2026-11-30-claims.md. This file corrects what 385 and 386 banked wrongly on org 28030.

    Wrong in 386, corrected here:
    - Email counts were filed COPIES and per-address occurrences. Distinct emails (sender, sent time, subject, To, Cc) with an
      orionconstruction.ca address: 461 (616 files): 367 on 31165-01 from 5 Nov 2024, 92 on 70063-01 from 14 May 2026, 2 on
      30865-01 in Jun 2023. Per person: Jeremy Paquin 357, Aiden Virani 220, Cameron Archer 216, Josh Udell 62, Mike Baloc 26,
      Joshua Gaglardi 3. Jason Stuart sent 27.
    - Nanak Foods is 297,000 sq ft on Orion's own page (330,000 is BC Business, Oct 2024). Recycle BC: 19 Nov 2026 is the
      release date ("construction is officially underway"), not a groundbreaking date.
    - The Riverport work row kept the role "Applicant and design-builder"; the city file says owner's representative and
      construction manager. Role is part of the row's key, so both are rewritten together.
    New, read in Deltek and filed mail on 30 Nov:
    - Rory Beirne leads KOR's modular work: 31017-02 Langford Central "Modular Construction Above L4" (Evantra, 608.5 h,
      $146,200 invoiced, last time Aug 2024); Emerge Modular 31166 3584 East Blvd (316.5 h, last time 13 Nov 2026), 31142 3663 W
      48th Ave (271 h), 31029 Saanich prefabricated homes (180.5 h). None is a hotel.
    - A third contact: 70059-01 4949 Byrne Rd, Burnaby (Christopher Bozyk Architects, John Markulin, inactive): 6 emails 11-17
      Jun 2024 forwarding an RFI from Orion estimator Fernando Caramelo; nothing later.
    - Riverport: on Richmond's list of 2 Nov 2026 the rezoning is "Pending Final" and the permit at "Council"; not in council
      minutes 13 Jul to 9 Nov 2026.

    Rerunnable: facts by NOT EXISTS on their key, supersedes guarded by type and live state, updates by exact prior text or key.
    Not covered: OrgFact and CrmTouchpoint still have no application reader (board row 1641); the narratives carry the same
    corrections for the org screen.
*/
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRAN;

DECLARE @org BIGINT = 28030;
DECLARE @provider NVARCHAR(100) = N'Orion-Hone-2026-11-30';
DECLARE @by NVARCHAR(100) = N'BrainDecompose-2026-11-30';
DECLARE @now DATETIMEOFFSET = SYSDATETIMEOFFSET();
IF NOT EXISTS (SELECT 1 FROM opportunities.OrgFact WHERE CanonicalOrgId = @org AND NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', '28030|deltek|2026-11-30|v2'), 2))
    THROW 50001, N'387: run 386 first', 1;

/* Facts: v3 supersede the v2 DeltekLink and WarmChannel */
DECLARE @f TABLE (k VARCHAR(100), oldk VARCHAR(100), ft NVARCHAR(40), body NVARCHAR(MAX));
INSERT @f VALUES
 ('28030|deltek|2026-11-30|v3', '28030|deltek|2026-11-30|v2', N'DeltekLink',
  N'Two live KOR jobs with Orion as GC; Orion is not a client on either and has never been invoiced. 31165-01 7883 199 St, Langley (BC Builds): client Edgar Development, PM Jason Stuart, fee $65,000, 703.5 h from Jan 2025, invoiced $49,460 to 31 Oct 2026. 70063-01 TELUS Regent CO, 2212 W 10th Ave / 2221 Marstrand Ave, Vancouver: client TELUS c/o Ledcor Property Investments, PM John Markulin, fee $40,000, 186 h from Jul 2025, invoiced $28,800 to 30 Sep 2026. Filed mail: 461 distinct emails with orionconstruction.ca (616 filed copies): 367 on 31165 from 5 Nov 2024, 92 on 70063 from 14 May 2026, last 24 Nov 2026. Earlier brush: 70059-01 4949 Byrne Rd, Burnaby (Bozyk Architects, John Markulin, inactive), 6 emails in Jun 2024 with an RFI from Orion estimator Fernando Caramelo, nothing after. Not Orion: 30692-06 (a Pitt Meadows building named The Orion), CRM 894 (Bucci''s Fleetwood Orion).'),
 ('28030|warm|2026-11-30|v3', '28030|warm|2026-11-30|v2', N'WarmChannel',
  N'Routes in: (1) Jason Stuart, 31165-01: Jeremy Paquin is on 357 of our emails, Aiden Virani 220, Cameron Archer 216, all on that job; Jason sent 27. (2) John Markulin, 70063-01, with PM Josh Udell (62 emails) and superintendent Mike Baloc (26). (3) Rory Beirne leads KOR''s modular work, the likely reason Orion called him: 31017-02 Langford Central "Modular Construction Above L4" (Evantra, 608.5 h, $146,200 invoiced, 2024) and Emerge Modular jobs 31166, 31142, 31029; none is a hotel. (4) Hotels: Northland Properties (founded by Joshua Gaglardi''s uncle) 60058 Sutton Place Winnipeg and 60062 Sandman Revelstoke, John Bryson; 60061 Bridgeport Phase 3 Hotel 2, Richmond, Omar Alcazar Pastrana. Nobody at KOR reports knowing Joshua Gaglardi. Rory Beirne, 30 Nov 2026: Orion asked KOR about a Richmond warehouse and modular hotel (Riverport, DP 24-012108).');

INSERT INTO opportunities.OrgFact (NaturalKey, CanonicalOrgId, FactType, Body, SourceRef, ObservedAtUtc, Confidence, CreatedAtUtc, CreatedBy)
SELECT CONVERT(varchar(40), HASHBYTES('SHA1', f.k), 2), @org, f.ft, f.body, N'Deltek PR/LD/LedgerAR and KorEmailIndex read 2026-11-30; docs/dossiers/orion-construction-2026-11-30-claims.md', @now, N'High', SYSUTCDATETIME(), @by
FROM @f f WHERE NOT EXISTS (SELECT 1 FROM opportunities.OrgFact x WHERE x.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', f.k), 2));

UPDATE o SET SupersededByFactId = n.Id, RetiredAtUtc = @now, RetiredReason = N'Email counts were filed copies, not distinct emails; superseded by the verified fact (migration 387)'
FROM opportunities.OrgFact o
JOIN @f f ON o.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', f.oldk), 2)
JOIN opportunities.OrgFact n ON n.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', f.k), 2)
WHERE o.CanonicalOrgId = @org AND o.FactType = f.ft AND o.RetiredAtUtc IS NULL;
IF (SELECT COUNT(*) FROM opportunities.OrgFact o JOIN @f f ON o.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', f.oldk), 2) WHERE o.RetiredAtUtc IS NULL) <> 0
    THROW 50002, N'387: a v2 fact is still live', 1;

/* Riverport fact: add the status read on the city list */
UPDATE opportunities.OrgFact
   SET Body = Body + N' On Richmond''s list of 2 Nov 2026 the rezoning is "Pending Final" and the permit at "Council"; neither appears in council minutes 13 Jul to 9 Nov 2026.'
 WHERE CanonicalOrgId = @org AND NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', '28030|riverport|2026-11-30'), 2) AND Body NOT LIKE N'%Pending Final%';

/* People and touchpoints carrying the wrong counts */
UPDATE a SET Notes = N'On KOR''s 7883 199 St threads (220 filed emails). Title from Apollo, match confidence low', UpdatedAtUtc = @now
FROM opportunities.IntelPersonAffiliation a JOIN opportunities.IntelPerson p ON p.Id = a.IntelPersonId
WHERE a.CanonicalOrgId = @org AND p.Email = N'avirani@orionconstruction.ca' AND a.Notes LIKE N'%331 filed emails%';
UPDATE opportunities.CrmTouchpoint
   SET Summary = N'7883 199 St (31165-01): Jason Stuart on the Re-IFC coordination thread with Orion''s team (Jeremy Paquin on 357 of our emails, Aiden Virani 220, Cameron Archer 216, Nov 2024 to Oct 2026).'
 WHERE CanonicalOrgId = @org AND NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', 'orion|31165|2026-10-28'), 2) AND Summary LIKE N'%299 emails%';

/* Works */
UPDATE opportunities.IntelWork SET Notes = N'Automated food processing plant; 297,000 sq ft on Orion''s project page, 330,000 in BC Business (Oct 2024).', UpdatedAtUtc = @now
 WHERE CanonicalOrgId = @org AND ProjectName = N'Nanak Foods, Surrey' AND SourceProviderName = @provider;
UPDATE opportunities.IntelWork SET Notes = N'145,000 sq ft; announced as under construction 19 Nov 2026, completion 2028. Astria Properties manages development; Miller Waste Systems operates.', UpdatedAtUtc = @now
 WHERE CanonicalOrgId = @org AND ProjectName = N'Recycle BC materials recovery facility, 9336 River Rd, Delta' AND SourceProviderName = @provider;

DECLARE @rp NVARCHAR(500) = N'Riverport hotel and commercial-industrial, 14111 Entertainment Blvd, Richmond';
DECLARE @newrole NVARCHAR(100) = N'Owner''s representative and construction manager';
DECLARE @npn VARCHAR(500) = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LOWER(LTRIM(RTRIM(@rp))),' ',''),'.',''),',',''),'''',''),'-',''),'&',''),'/',''),'(',''),')',''),'+','');
UPDATE opportunities.IntelWork
   SET Role = @newrole, UpdatedAtUtc = @now,
       NaturalKey = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST(CAST(@org AS VARCHAR(20)) + '|' + @npn + '|' + LOWER(@newrole) AS VARCHAR(8000))), 2)
 WHERE CanonicalOrgId = @org AND ProjectName = @rp AND Role = N'Applicant and design-builder';
IF (SELECT COUNT(*) FROM opportunities.IntelWork WHERE CanonicalOrgId = @org AND ProjectName = @rp AND Role = @newrole AND RetiredAtUtc IS NULL) <> 1
    THROW 50003, N'387: Riverport work row not as expected', 1;

/* Narrative: the action paragraph, in place */
UPDATE opportunities.IntelNarrative SET LastSeenAtUtc = @now, UpdatedAtUtc = @now,
  ParagraphText = N'Pursue. Orion asked Rory Beirne in Nov 2026 about Riverport, 14111 Entertainment Blvd, Richmond: a 124-room six-storey hotel (modular, per Orion) and a two-storey tilt-up commercial-industrial building. Orion is owner''s representative and construction manager there; Jeremy Paquin, the named contact, is on 357 of our emails on 7883 199 St with Jason Stuart. Ask first who the "professional engineer" already on the structural design is. Lead with the two live jobs, Rory''s own modular work (Langford Central, Emerge Modular), KOR''s hotels for Northland and its Richmond hotel at Bridgeport. Likely decision-makers by title: VP Development Braden Smith, Pre-construction Manager Paul Bangma, Director of Estimating Estefan Theron.'
 WHERE Id = 12898 AND CanonicalOrgId = @org AND NarrativeType = N'Action';
IF @@ROWCOUNT <> 1 THROW 50004, N'387: narrative 12898 not found', 1;

SELECT (SELECT COUNT(*) FROM opportunities.OrgFact WHERE CanonicalOrgId=@org AND RetiredAtUtc IS NULL) LiveFacts,
       (SELECT COUNT(*) FROM opportunities.OrgFact WHERE CanonicalOrgId=@org AND RetiredAtUtc IS NULL AND (Body LIKE N'%616 emails%' OR Body LIKE N'%514%')) FactsWithOldCounts,
       (SELECT COUNT(*) FROM opportunities.IntelPersonAffiliation WHERE CanonicalOrgId=@org AND Notes LIKE N'%331 filed%') OldAffNotes,
       (SELECT COUNT(*) FROM opportunities.CrmTouchpoint WHERE CanonicalOrgId=@org AND Summary LIKE N'%299 emails%') OldTouch,
       (SELECT COUNT(*) FROM opportunities.IntelWork WHERE CanonicalOrgId=@org AND RetiredAtUtc IS NULL) Works,
       (SELECT Role FROM opportunities.IntelWork WHERE CanonicalOrgId=@org AND ProjectName=@rp) RiverportRole;

COMMIT;

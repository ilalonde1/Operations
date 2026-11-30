/*
    KorOpportunitiesDb 386: Orion Construction, second hone pass (board row 8957; Ian 30 Nov "Spend whatever you need to hone this all
    then give me a finalized dossier"). Builds on 385 (org 28030).

    New since 385, every item read on 30 Nov 2026:
    - KOR's own record. Filed mail (KorEmailIndex.dbo.Emails, sender or To/Cc on orionconstruction.ca): 616 emails, 5 Jun 2023 to
      24 Nov 2026, filed under 31165-01 (502), 70063-01 (91), 31184-01 (16), 30914-01 (4), 30865-01 (2), 31056-01 (1). Read by
      subject: the 31184, 30914 and 31056 mail is Edgar 7883 and Telus Regent mail filed under the wrong job; 30865 (Chloe, 2023) only
      copies one Orion address. So KOR has TWO jobs with Orion as GC:
        31165-01 7883 199 St, Langley - client Edgar Development, PM Jason Stuart, fee $65,000, 703.5 h, invoiced $49,460.29 on revenue
                 accounts 4001/4003/4220 (TransType IN), last invoice 31 Oct 2026.
        70063-01 Telus CO Building REGENT - client TELUS c/o Ledcor Property Investments, PM John Markulin, fee $40,000, 186 h, invoiced
                 $28,800.00 (4001, IN), last invoice 30 Sep 2026, last receipt 26 Nov 2026. Its mail names Marstrand Ave (the CoV
                 encroachment, shoring anchors under the existing CO), so Vancouver permit BP-2025-03233 at 2221 Marstrand Ave, Orion
                 Commercial Construction as contractor, is this job. 385 left that unconfirmed; it is confirmed here.
      Orion people on KOR threads (address counts across To/Cc/From): Jeremy Paquin 514, Aiden Virani 331, Cameron Archer 321, Josh
      Udell 59, Mike Baloc 26, Amitoz Kandola 20, Josh Teller 12, Natalia Zapata 8, Joshua Gaglardi 5 (the Mar 2025 "Project Pause
      per TOL Request" thread on 31165).
    - Apollo enrichment (15 credits): Paul Bangma, Pre-construction Manager since May 2020, ex-Bird Construction BD Manager 2013-20
      (email verified); Myles Halstead and Michael Chang emails verified (were PatternInferred); Aiden Virani Director, Multifamily
      Construction (Apollo match confidence low, on his own address); Josh Udell PM since Nov 2023.
    - KOR is Northland Properties' hotel engineer (Deltek: Winnipeg Sutton Place 60058, 3,202.5 h; Sandman Revelstoke 60062, 1,684 h,
      both John Bryson) and has a Richmond hotel (60061 Bridgeport Phase 3 Hotel 2, 1,590.5 h, Omar Alcazar Pastrana). Northland is
      the Gaglardi family's company (Bob Gaglardi, Joshua's uncle).

    - Web research, each item checked against its page by the lead: Riverport's owner is 14111 Entertainment Blvd. Investments Ltd.
      with Orion as owner's representative and construction manager (Richmond DPP package 24 Jun 2026, pp. 48 and 60; p. 64 says
      "Structural design is underway by a professional engineer"); Weiler Smith Bowers and Krahn are Orion's tilt-up engineers
      (tilt-up.org 6437, 6731); Aura, Impera and Amadeus are six-storey wood frame for Cedar Coast Capital (Orion project pages).
      Searched and not found: liens, lawsuits or WorkSafeBC orders (CanLII and the registries were not reachable, so not checked).

    Writes on org 28030: 7 people (+ Apollo upgrades on 2 emails and LinkedIn on 8), 3 past touchpoints, 1 WorkedWith edge (John
    Markulin - Josh Udell), the Telus and Riverport work notes, 4 more works, the DeltekLink and WarmChannel facts superseded by
    fuller ones, 3 new facts (CompetitorNote, MarketFocus, DeliveryModel for Riverport), both narratives refreshed.
    Keys as in 385 (IntelNaturalKey). Rerunnable: people/affiliations by MERGE, the rest by NOT EXISTS, supersede guarded.

    Not covered: the 4 Orion people with no title are banked with the job they appear on as title. OrgFact, CrmTouchpoint and
    IntelPersonRelation have no application reader (board row 1641); what Rory needs is also in the narratives and works.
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
DECLARE @enr BIGINT = (SELECT Id FROM opportunities.CanonicalOrgEnrichment WHERE CanonicalOrgId = @org AND ProviderName = @provider);
IF @enr IS NULL THROW 50001, N'386: run 385 first', 1;

/* Upgrades to people from 385 */
UPDATE opportunities.IntelPerson SET EmailSource = N'Apollo', EmailConfidence = 90, SourceConfidence = N'High', EmailCheckedAtUtc = @now, UpdatedAtUtc = @now
 WHERE Email IN (N'mhalstead@orionconstruction.ca', N'mchang@orionconstruction.ca') AND EmailSource = N'PatternInferred';
UPDATE p SET LinkedinUrl = COALESCE(p.LinkedinUrl, v.li), UpdatedAtUtc = @now
FROM opportunities.IntelPerson p JOIN (VALUES
 (N'jgaglardi@orionconstruction.ca', N'http://www.linkedin.com/in/joshua-gaglardi'),
 (N'carcher@orionconstruction.ca',   N'http://www.linkedin.com/in/cameron-archer-a12436b5'),
 (N'bsmith@orionconstruction.ca',    N'http://www.linkedin.com/in/braden-smith-176aab4a'),
 (N'jpaquin@orionconstruction.ca',   N'http://www.linkedin.com/in/jeremy-j-paquin'),
 (N'etheron@orionconstruction.ca',   N'http://www.linkedin.com/in/estefan-theron-22977a113'),
 (N'mortlieb@orionconstruction.ca',  N'http://www.linkedin.com/in/mikhailortlieb'),
 (N'ksaunders@orionconstruction.ca', N'http://www.linkedin.com/in/kayla-saunders-48b56488'),
 (N'mchang@orionconstruction.ca',    N'http://www.linkedin.com/in/mchechang')
) AS v(em, li) ON p.Email = v.em;

/* New people */
DECLARE @c TABLE (Person NVARCHAR(200), Title NVARCHAR(200), Email NVARCHAR(200), Li NVARCHAR(400), ESrc NVARCHAR(40), EConf INT, Conf NVARCHAR(20), Notes NVARCHAR(400),
                  NormName NVARCHAR(200), NormTitle NVARCHAR(200), PKey CHAR(40), AffKey CHAR(40), PersonId BIGINT);
INSERT @c (Person, Title, Email, Li, ESrc, EConf, Conf, Notes) VALUES
 (N'Paul Bangma',    N'Pre-construction Manager',             N'pbangma@orionconstruction.ca', N'http://www.linkedin.com/in/paul-bangma-38269175', N'Apollo', 90, N'High', N'At Orion since May 2020; Bird Construction 2003-2020 (PM, then BD Manager 2013-20). Apollo, 30 Nov 2026'),
 (N'Aiden Virani',   N'Director, Multifamily Construction',   N'avirani@orionconstruction.ca', NULL, N'asis', 95, N'Medium', N'On KOR''s 7883 199 St threads (331 filed emails). Title from Apollo, match confidence low'),
 (N'Josh Udell',     N'Project Manager',                      N'judell@orionconstruction.ca',  N'http://www.linkedin.com/in/josh-udell-5384ab201', N'asis', 95, N'High', N'Orion PM on TELUS Regent (KOR 70063-01, John Markulin); at Orion since Nov 2023'),
 (N'Mike Baloc',     N'Superintendent',                       N'mbaloc@orionconstruction.ca',  NULL, N'asis', 95, N'High', N'Site superintendent on TELUS Regent (KOR 70063-01)'),
 (N'Natalia Zapata', N'Project team, 7883 199 St',            N'nzapata@orionconstruction.ca', NULL, N'asis', 95, N'Medium', N'Title not found; on KOR''s 31165-01 threads'),
 (N'Amitoz Kandola', N'Project team, TELUS Regent',           N'akandola@orionconstruction.ca',NULL, N'asis', 95, N'Medium', N'Title not found; on KOR''s 70063-01 threads'),
 (N'Joshua Teller',  N'Project team, TELUS Regent',           N'jteller@orionconstruction.ca', N'http://www.linkedin.com/in/joshua-teller-73b32532', N'asis', 95, N'Medium', N'Title not found; on KOR''s 70063-01 threads');

UPDATE @c SET
  NormName = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LOWER(LTRIM(RTRIM(Person))),' ',''),'.',''),',',''),'''',''),'-',''),'&',''),'/',''),'(',''),')',''),'+',''),
  NormTitle = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LOWER(LTRIM(RTRIM(Title))),' ',''),'.',''),',',''),'''',''),'-',''),'&',''),'/',''),'(',''),')',''),'+',''),
  PKey = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST(LOWER(LTRIM(RTRIM(Email))) AS VARCHAR(8000))), 2);

MERGE opportunities.IntelPerson WITH (HOLDLOCK) AS T
USING (SELECT * FROM @c) AS S ON T.NaturalKey = S.PKey
WHEN MATCHED THEN UPDATE SET Email = COALESCE(T.Email, S.Email), LinkedinUrl = COALESCE(T.LinkedinUrl, S.Li), LastSeenAtUtc = @now, UpdatedAtUtc = @now
WHEN NOT MATCHED THEN INSERT (SourceProviderName, SourceEnrichmentId, SourceConfidence, NaturalKey, FirstSeenAtUtc, LastSeenAtUtc, DisplayName, NormalizedName, Email, EmailSource, EmailConfidence, EmailCheckedAtUtc, LinkedinUrl)
   VALUES (@provider, @enr, S.Conf, S.PKey, @now, @now, S.Person, S.NormName, S.Email, S.ESrc, S.EConf, @now, S.Li);
UPDATE c SET c.PersonId = p.Id FROM @c c JOIN opportunities.IntelPerson p ON p.NaturalKey = c.PKey;
IF EXISTS (SELECT 1 FROM @c WHERE PersonId IS NULL) THROW 50002, N'386: a person did not resolve', 1;
UPDATE @c SET AffKey = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST(CAST(PersonId AS VARCHAR(20)) + '|' + CAST(@org AS VARCHAR(20)) + '|' + NormTitle AS VARCHAR(8000))), 2);
MERGE opportunities.IntelPersonAffiliation WITH (HOLDLOCK) AS T
USING (SELECT * FROM @c) AS S ON T.NaturalKey = S.AffKey
WHEN MATCHED THEN UPDATE SET LastSeenAtUtc = @now, UpdatedAtUtc = @now
WHEN NOT MATCHED THEN INSERT (SourceProviderName, SourceEnrichmentId, SourceConfidence, NaturalKey, FirstSeenAtUtc, LastSeenAtUtc, IntelPersonId, CanonicalOrgId, Title, IsCurrent, Notes)
   VALUES (@provider, @enr, S.Conf, S.AffKey, @now, @now, S.PersonId, @org, S.Title, 1, S.Notes);

DECLARE @udell BIGINT = (SELECT Id FROM opportunities.IntelPerson WHERE Email = N'judell@orionconstruction.ca');
DECLARE @paquin BIGINT = (SELECT Id FROM opportunities.IntelPerson WHERE Email = N'jpaquin@orionconstruction.ca');
DECLARE @josh BIGINT = (SELECT Id FROM opportunities.IntelPerson WHERE Email = N'jgaglardi@orionconstruction.ca');

/* Edge and touchpoints (past events) */
INSERT INTO opportunities.IntelPersonRelation (NaturalKey, FromPersonId, ToPersonId, RelationType, Context, EvidencedAtUtc, SourceProviderName, SourceRef, CreatedAtUtc, UpdatedAtUtc)
SELECT CONVERT(varchar(40), HASHBYTES('SHA1', 'udell|markulin|workedwith'), 2), @udell, 7360, N'WorkedWith',
       N'TELUS Regent (KOR 70063-01): Josh Udell is Orion''s PM, John Markulin KOR''s; weekly "Telus Regent Meeting" threads to 24 Nov 2026.',
       CAST('2026-11-24T00:02:35+00:00' AS DATETIMEOFFSET), @by, N'KorEmailIndex 70063-01, read 2026-11-30', @now, @now
WHERE NOT EXISTS (SELECT 1 FROM opportunities.IntelPersonRelation r WHERE r.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', 'udell|markulin|workedwith'), 2));

INSERT INTO opportunities.CrmTouchpoint (NaturalKey, CanonicalOrgId, EngagementId, IntelPersonId, Kind, OccurredAtUtc, Summary, KorStaff, CreatedBy, CreatedAtUtc)
SELECT CONVERT(varchar(40), HASHBYTES('SHA1', v.k), 2), @org, NULL, v.p, N'Email', v.at, v.s, v.staff, @by, @now
FROM (VALUES
 ('orion|31165|2026-10-28', @paquin, CAST('2026-10-28T18:48:04+00:00' AS DATETIMEOFFSET), N'7883 199 St (31165-01): Jason Stuart on the Re-IFC coordination thread with Orion''s team (Jeremy Paquin, Aiden Virani; Cameron Archer copied on 299 emails Nov 2024 to Oct 2026).', N'Jason Stuart'),
 ('orion|70063|2026-11-24', @udell, CAST('2026-11-24T00:02:35+00:00' AS DATETIMEOFFSET), N'TELUS Regent (70063-01): weekly site meeting thread with Orion PM Josh Udell and superintendent Mike Baloc; shotcrete mix and secant guidewall reviewed Jul-Oct 2026.', N'John Markulin'),
 ('orion|31165|2025-03-25', @josh, CAST('2025-03-25T00:00:00+00:00' AS DATETIMEOFFSET), N'7883 199 St (31165-01): Joshua Gaglardi copied on Edgar''s "Project Pause per TOL Request" thread; the job restarted and KOR invoiced through Oct 2026.', N'Jason Stuart')
) AS v(k, p, at, s, staff)
WHERE NOT EXISTS (SELECT 1 FROM opportunities.CrmTouchpoint t WHERE t.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', v.k), 2));

/* The Telus work row: KOR's job, confirmed */
UPDATE opportunities.IntelWork SET UpdatedAtUtc = @now, LastSeenAtUtc = @now,
  Notes = N'1-storey post-disaster telecom building with basement, replacing the existing CO. BP-2025-03233, issued 22 May 2026. KOR is structural engineer: Deltek 70063-01 TELUS Regent, PM John Markulin, client TELUS c/o Ledcor Property Investments.'
 WHERE CanonicalOrgId = @org AND ProjectName = N'TELUS central office, 2221 Marstrand Ave, Vancouver' AND SourceProviderName = @provider;
IF @@ROWCOUNT <> 1 THROW 50003, N'386: Telus work row not as written by 385', 1;

/* Facts: fuller versions supersede 300 (DeltekLink) and 302 (WarmChannel) */
DECLARE @f TABLE (k VARCHAR(100), ft NVARCHAR(40), conf NVARCHAR(20), body NVARCHAR(MAX), old BIGINT);
INSERT @f VALUES
 ('28030|deltek|2026-11-30|v2', N'DeltekLink', N'High',
  N'Two live KOR jobs with Orion as GC. 31165-01 7883 199 St, Langley (BC Builds): client Edgar Development, PM Jason Stuart, fee $65,000, 703.5 h from Jan 2025, invoiced $49,460 to 31 Oct 2026. 70063-01 TELUS Regent CO, 2212 W 10th Ave / 2221 Marstrand Ave, Vancouver: client TELUS c/o Ledcor Property Investments, PM John Markulin, fee $40,000, 186 h from Jul 2025, invoiced $28,800 to 30 Sep 2026. Filed mail: 616 emails with orionconstruction.ca, Jun 2023 to 24 Nov 2026. Deltek contact: Jeremy Paquin. Not Orion: 30692-06 (a Pitt Meadows building named The Orion), CRM 894 (Bucci''s Fleetwood Orion).', 300),
 ('28030|warm|2026-11-30|v2', N'WarmChannel', N'High',
  N'Routes in: (1) Jason Stuart, 31165-01, daily contact with Jeremy Paquin and Aiden Virani; Cameron Archer copied throughout. (2) John Markulin, 70063-01, with PM Josh Udell. (3) Family: Joshua Gaglardi is the nephew of Northland Properties founder Bob Gaglardi; KOR is Northland''s hotel engineer (Sutton Place Winnipeg 60058, Sandman Revelstoke 60062, John Bryson), though John Bryson has not met Joshua. (4) KOR''s Richmond hotel: 60061 Bridgeport Phase 3 Hotel 2 (Omar Alcazar Pastrana). Rory Beirne, 30 Nov 2026: Orion asked KOR about a Richmond warehouse and modular hotel (Riverport, DP 24-012108).', 302);

INSERT INTO opportunities.OrgFact (NaturalKey, CanonicalOrgId, FactType, Body, SourceRef, ObservedAtUtc, Confidence, CreatedAtUtc, CreatedBy)
SELECT CONVERT(varchar(40), HASHBYTES('SHA1', f.k), 2), @org, f.ft, f.body, N'Deltek PR/LD/LedgerAR, KorEmailIndex, Apollo; read 2026-11-30', @now, f.conf, SYSUTCDATETIME(), @by
FROM @f f WHERE NOT EXISTS (SELECT 1 FROM opportunities.OrgFact x WHERE x.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', f.k), 2));
UPDATE o SET SupersededByFactId = n.Id, RetiredAtUtc = @now, RetiredReason = N'Superseded by the fuller fact of 30 Nov 2026 (migration 386)'
FROM opportunities.OrgFact o JOIN @f f ON f.old = o.Id
JOIN opportunities.OrgFact n ON n.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', f.k), 2)
WHERE o.CanonicalOrgId = @org AND o.RetiredAtUtc IS NULL;

/* Research facts (web, 30 Nov 2026; each checked against its source page by the lead) */
INSERT INTO opportunities.OrgFact (NaturalKey, CanonicalOrgId, FactType, Body, SourceUrl, SourceRef, ObservedAtUtc, Confidence, CreatedAtUtc, CreatedBy)
SELECT CONVERT(varchar(40), HASHBYTES('SHA1', v.k), 2), @org, v.ft, v.body, v.url, v.ref, @now, v.conf, SYSUTCDATETIME(), @by
FROM (VALUES
 ('28030|competitor|2026-11-30', N'CompetitorNote', N'High',
  N'Orion''s structural engineers on record are all on tilt-up industrial: Weiler Smith Bowers on Coastal Heights DC (Skechers), Campbell Heights Industrial Centre V and One95 Business Park, Surrey; Krahn Engineering on Astria Hollywood, Kelowna. No structural engineer is named on any Orion multi-family job (Aura, Impera, Amadeus) other than KOR on 7883 199 St. On Riverport the applicant told Richmond''s design panel "Structural design is underway by a professional engineer" (staff report, 1 Jun 2026) - the engineer is not named, so ask who before pricing.',
  N'https://tilt-up.org/projects/profile/?id=6437', N'tilt-up.org profiles 6437, 6728, 6727, 6731; Richmond DPP package 24 Jun 2026 p.64'),
 ('28030|market|2026-11-30', N'MarketFocus', N'High',
  N'Wood-frame rental for Cedar Coast Capital Corporation is Orion''s multi-family line: Aura, 870 McCallum Rd, Langford (84 units, 6 storeys, opened 25 Jun 2026); Impera, Langford (131 units, 6 storeys, 2 levels underground parking); Amadeus, 156 Tranquille Rd, Kamloops (98 units, 5 wood storeys on a concrete podium, opened Jun 2026). Okanagan work is Astria''s industrial: Astria Hollywood and Link Academy, Kelowna. Also Arbutus Landing retail, Colwood (Astria). 2026 starts: Recycle BC facility, Delta (145,000 sf); ACSI cyclotron plant, Surrey (48,000 sf); Cade Barr Business Park, Mission (400,000 sf, Cedar Coast). Entered Calgary 2025 (Astria Horizon). Second Richmond file: rezoning of 8800 Odlin Cr for two 2-storey buildings.',
  N'https://orionconstruction.ca/projects/', N'orionconstruction.ca project pages; astriaproperties.com; Goldstream Gazette 25 Jun 2026; Recycle BC'),
 ('28030|riverport|2026-11-30', N'DeliveryModel', N'High',
  N'Riverport, 14111 Entertainment Blvd, Richmond: Orion Commercial Construction is Owner''s Representative and Construction Manager for 14111 Entertainment Blvd. Investments Ltd. (directors Rajeev Nijjar, Bhupinder Nijjar, Jagraj Sandhu); the owner''s address is care of Orion, attention Jeremy Paquin, Development Manager. RZ 24-012103 and DP 24-012108 filed 12 Apr 2024; DP supported 24 Jun 2026. Lot 2: 2-storey, 33-unit commercial-industrial building, largely tilt-up, with rooftop parking. Lot 3: 6-storey, 124-room hotel, EIFS with brick base; brand, operator, structural system and any modular supplier are not in the city file. Building permit waits on an upgrade to the private Riverport wastewater plant (Bluestem Utilities).',
  N'https://citycouncil.richmond.ca/agendafiles/Open_DPP_6-24-2026.pdf', N'Richmond DPP package 24 Jun 2026 pp.48-64')
) AS v(k, ft, conf, body, url, ref)
WHERE NOT EXISTS (SELECT 1 FROM opportunities.OrgFact f WHERE f.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', v.k), 2));

UPDATE opportunities.IntelWork SET UpdatedAtUtc = @now, LastSeenAtUtc = @now, Role = Role,
  Notes = N'124-room 6-storey hotel (modular, per Rory Beirne 30 Nov 2026; not stated in the city file) and a 2-storey, 33-unit tilt-up commercial-industrial building with rooftop parking, on a 3-lot subdivision of the 5.09 ha cinema site. Owner 14111 Entertainment Blvd. Investments Ltd.; Orion is owner''s representative and construction manager (Jeremy Paquin). DP 24-012108, architect Architecture Panel Inc.; panel support 24 Jun 2026.'
 WHERE CanonicalOrgId = @org AND ProjectName LIKE N'Riverport hotel and commercial-industrial%' AND SourceProviderName = @provider;
IF @@ROWCOUNT <> 1 THROW 50004, N'386: Riverport work row not as written by 385', 1;

/* More works for the org screen */
DECLARE @w TABLE (pn NVARCHAR(500), role NVARCHAR(100), yr NVARCHAR(20), note NVARCHAR(1000), npn NVARCHAR(500), k CHAR(40));
INSERT @w (pn, role, yr, note) VALUES
 (N'Aura, 870 McCallum Rd, Langford', N'General contractor', N'2026', N'84 rental homes, 6-storey wood frame, 78,576 sq ft, 2 levels underground parking. Client Cedar Coast Capital. Opened 25 Jun 2026.'),
 (N'Amadeus, 156 Tranquille Rd, Kamloops', N'General contractor', N'2026', N'98 rental homes plus commercial, 5 wood-frame storeys on a concrete podium, 66,543 sq ft. Client Cedar Coast Capital. Opened Jun 2026.'),
 (N'Astria Hollywood, Kelowna', N'Design-builder', N'2025', N'32,000 sq ft tilt-up build-to-lease for Canada Post. Developer Astria Properties. Structural engineer Krahn Engineering.'),
 (N'Recycle BC materials recovery facility, 9336 River Rd, Delta', N'Design-builder', N'2026', N'145,000 sq ft; groundbreaking 19 Nov 2026, completion 2028. With Astria Properties and Miller Waste Systems.');
UPDATE @w SET npn = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LOWER(LTRIM(RTRIM(pn))),' ',''),'.',''),',',''),'''',''),'-',''),'&',''),'/',''),'(',''),')',''),'+','');
UPDATE @w SET k = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST(CAST(@org AS VARCHAR(20)) + '|' + npn + '|' + LOWER(LTRIM(RTRIM(role))) AS VARCHAR(8000))), 2);
INSERT INTO opportunities.IntelWork (SourceProviderName, SourceEnrichmentId, SourceConfidence, NaturalKey, FirstSeenAtUtc, LastSeenAtUtc, CreatedAtUtc, UpdatedAtUtc, CanonicalOrgId, ProjectName, NormalizedProjectName, Role, YearApprox, Notes)
SELECT @provider, @enr, N'High', w.k, @now, @now, @now, @now, @org, w.pn, w.npn, w.role, w.yr, w.note
FROM @w w WHERE NOT EXISTS (SELECT 1 FROM opportunities.IntelWork x WHERE x.NaturalKey = w.k);
UPDATE opportunities.IntelWork SET Notes = N'131 rental homes, 6-storey wood frame, 108,927 sq ft, 2 levels underground parking. Client Cedar Coast Capital (orionconstruction.ca).', UpdatedAtUtc = @now
 WHERE CanonicalOrgId = @org AND ProjectName = N'Impera, Langford' AND SourceProviderName = @provider;

/* Narratives, in place on the pipeline's keys */
UPDATE opportunities.IntelNarrative SET LastSeenAtUtc = @now, UpdatedAtUtc = @now,
  ParagraphText = N'Orion Construction (registered ORION COMMERCIAL CONSTRUCTION LTD.) is a Langley design-builder and construction manager founded in 2018 by President Joshua Gaglardi, nephew of Northland Properties founder Bob Gaglardi. About 80 staff, offices in Langley and Langford. Three lines of work: tilt-up industrial (Weiler Smith Bowers is its usual engineer), six-storey wood-frame rental for Cedar Coast Capital in Langford and Kamloops, and development with sister company Astria Properties. KOR is the structural engineer on two live Orion jobs: 31165-01, 7883 199 St, Langley (Jason Stuart) and 70063-01, TELUS Regent, Vancouver (John Markulin).'
 WHERE Id = 12897 AND CanonicalOrgId = @org AND NarrativeType = N'Current';
IF @@ROWCOUNT <> 1 THROW 50005, N'386: narrative 12897 not found', 1;
UPDATE opportunities.IntelNarrative SET LastSeenAtUtc = @now, UpdatedAtUtc = @now,
  ParagraphText = N'Pursue. Orion asked Rory Beirne in Nov 2026 about Riverport, 14111 Entertainment Blvd, Richmond: a 124-room six-storey hotel (modular, per Orion) and a two-storey tilt-up commercial-industrial building. Orion is owner''s representative and construction manager there; Jeremy Paquin, the named contact, already works with Jason Stuart on 7883 199 St. Ask first who the "professional engineer" already on the structural design is. Lead with the two live jobs, KOR''s hotels for Northland (the Gaglardi family firm) and its Richmond hotel at Bridgeport. Decision-makers: VP Development Braden Smith, Pre-construction Manager Paul Bangma, Director of Estimating Estefan Theron.'
 WHERE Id = 12898 AND CanonicalOrgId = @org AND NarrativeType = N'Action';
IF @@ROWCOUNT <> 1 THROW 50006, N'386: narrative 12898 not found', 1;

SELECT o.Id,
 (SELECT COUNT(*) FROM opportunities.IntelPersonAffiliation x WHERE x.CanonicalOrgId=o.Id AND x.RetiredAtUtc IS NULL AND x.IsCurrent=1) AS CurrentPeople,
 (SELECT COUNT(*) FROM opportunities.OrgFact x WHERE x.CanonicalOrgId=o.Id AND x.RetiredAtUtc IS NULL) AS LiveFacts,
 (SELECT COUNT(*) FROM opportunities.CrmTouchpoint x WHERE x.CanonicalOrgId=o.Id) AS Touchpoints,
 (SELECT COUNT(*) FROM opportunities.IntelWork x WHERE x.CanonicalOrgId=o.Id AND x.RetiredAtUtc IS NULL) AS Works,
 (SELECT COUNT(*) FROM opportunities.IntelPerson p WHERE p.Email LIKE N'%@orionconstruction.ca' AND p.EmailSource = N'PatternInferred') AS StillPattern
FROM opportunities.CanonicalOrg o WHERE o.Id = @org;

COMMIT;

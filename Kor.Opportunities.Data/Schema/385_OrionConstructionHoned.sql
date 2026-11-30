/*
    KorOpportunitiesDb 385: Orion Construction honed into the BD brain (board row 8944; Ian 30 Nov 2026 "go", after Rory Beirne's
    email "RE: Orion Construction - experience" of 30 Nov asking what KOR has done with Orion).

    Before this file, on 30 Nov: orgs 271670 "Orion Construction" (registry SP, trade name) and 28030 "ORION COMMERCIAL CONSTRUCTION
    LTD." (BC company) - same business number 742287717, both registered 25 Jul 2018 - were merged 271670 -> 28030 through
    tools/BdCanonicalDedup (orion-merge-2026-11-30.csv; allowlist dedup-non-similar-allowlist.d/orion-2026-11-30.csv). Read back:
    271670 gone, ledger row present, its MPI GC link (project 2930) and alias on 28030.

    What this writes, all on org 28030:
    - 13 people with current affiliations. Emails: 11 from Hunter domain-search of orionconstruction.ca (30 Nov, verification
      'valid', confidence 95-99), 2 built from Hunter's pattern {f}{last} (Myles Halstead, Michael Chang: PatternInferred).
      Titles: the leadership five from orionconstruction.ca/team; the rest from Apollo (refreshed Oct-Nov 2026).
    - 3 OrgFacts (DeltekLink, DeliveryModel, WarmChannel), 7 IntelWork rows, 1 IntelSignal.
    - The two live narratives (12897 Current, 12898 Action, from FirmNarrative June 2026) are updated in place: their keys are the
      pipeline's own (org|type, checked 30 Nov), so the next research run merges onto them rather than beside them.
    - IntelProject 857 and 4097 (project 2930, 7883 199 St) said the prime consultant/SE was "not identified ... likely embedded via
      Orion's design-build supply chain" and KorAngle "MONITOR - low priority". KOR is the structural engineer (Deltek 31165-01).
      Both are corrected in place; IntelProject is not versioned, so the old text survives only in this header.
    - One CRM engagement for the Richmond pursuit, owner Rory Beirne, stage 1. Its next-action date (Fri 4 Dec 2026) was chosen by
      the session, not by Rory.

    Keys follow IntelNaturalKey / IntelPersistenceService exactly (person: email; affiliation: personId|orgId|Normalize(title);
    work: orgId|Normalize(project)|role; signal: orgId|type|Normalize(subject); narrative: orgId|type; each part lower-cased).
    T-SQL reproduces the C# UTF-8 SHA1 only for ASCII input, so every hashed part here is ASCII. Rows go in by MERGE or NOT EXISTS
    on those keys and the enrichment row by NOT EXISTS on (org, provider), so the file can be run twice.

    Not covered: Joshua Gaglardi's family link (nephew of Bob Gaglardi, IntelPerson 13006/19627) is a fact, not an edge -
    IntelPersonRelation has no family type. The Pre-construction Manager Apollo lists ("Paul Ba...a") is not banked: no surname
    or email without an Apollo enrichment credit. Astria Properties has no canonical org; it is named in a fact only.
    Whether JM's Telus CO job (Deltek 70063-01 Regent, 2212 W 10th Ave) is the Marstrand Ave permit Orion holds is not confirmed.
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

IF NOT EXISTS (SELECT 1 FROM opportunities.CanonicalOrg WHERE Id = @org AND BcRegistryBusinessNumber = N'742287717')
    THROW 50001, N'385: org 28030 is not the Orion row read on 30 Nov', 1;
IF EXISTS (SELECT 1 FROM opportunities.CanonicalOrg WHERE Id = 271670)
    THROW 50002, N'385: 271670 still exists - run the BdCanonicalDedup merge first', 1;

IF NOT EXISTS (SELECT 1 FROM opportunities.CanonicalOrgEnrichment WHERE CanonicalOrgId = @org AND ProviderName = @provider)
    INSERT INTO opportunities.CanonicalOrgEnrichment (CanonicalOrgId, ProviderName, Status, Attempts, LastRefreshAtUtc, CreatedAtUtc, UpdatedAtUtc, Notes)
    VALUES (@org, @provider, N'ok', 1, @now, @now, @now, N'Hand hone 30 Nov 2026: Hunter domain-search, Apollo people search, orionconstruction.ca, Deltek, Richmond DPP 24 Jun 2026. Migration 385.');
DECLARE @enr BIGINT = (SELECT Id FROM opportunities.CanonicalOrgEnrichment WHERE CanonicalOrgId = @org AND ProviderName = @provider);

/* People */
DECLARE @c TABLE (Person NVARCHAR(200), Title NVARCHAR(200), Email NVARCHAR(200), ESrc NVARCHAR(40), EConf INT, Conf NVARCHAR(20), Notes NVARCHAR(400),
                  NormName NVARCHAR(200), NormTitle NVARCHAR(200), PKey CHAR(40), AffKey CHAR(40), PersonId BIGINT);
INSERT @c (Person, Title, Email, ESrc, EConf, Conf, Notes) VALUES
 (N'Joshua Gaglardi',   N'President',                                N'jgaglardi@orionconstruction.ca',   N'Hunter', 96, N'High',   N'Founder, 2018. Nephew of Northland Properties founder Bob Gaglardi (BC Business, Oct 2024). orionconstruction.ca/team'),
 (N'Myles Halstead',    N'Senior Vice President, Construction',      N'mhalstead@orionconstruction.ca',   N'PatternInferred', 60, N'Medium', N'Title from orionconstruction.ca/team; Apollo lists Director, Construction. Email from Hunter pattern {f}{last}, not seen.'),
 (N'Braden Smith',      N'Vice President, Development',              N'bsmith@orionconstruction.ca',      N'Hunter', 98, N'High',   N'orionconstruction.ca/team; Hunter valid'),
 (N'Cameron Archer',    N'Vice President, Strategic Partnerships',   N'carcher@orionconstruction.ca',     N'Hunter', 99, N'High',   N'orionconstruction.ca/team; Hunter valid'),
 (N'Michael Chang',     N'Vice President, Finance',                  N'mchang@orionconstruction.ca',      N'PatternInferred', 60, N'Medium', N'Title from orionconstruction.ca/team. Email from Hunter pattern {f}{last}, not seen. Not the Michael Chang at acmartin.com (13659).'),
 (N'Jeremy Paquin',     N'Senior Manager, Development',              N'jpaquin@orionconstruction.ca',     N'Hunter', 95, N'High',   N'In KOR Deltek contacts under Orion Construction; Hunter valid'),
 (N'Justin Vannpashak', N'Development Manager',                      N'jvannpashak@orionconstruction.ca', N'Hunter', 95, N'High',   N'Hunter valid'),
 (N'Estefan Theron',    N'Director, Estimating',                     N'etheron@orionconstruction.ca',     N'Hunter', 95, N'High',   N'Apollo and Hunter'),
 (N'Mikhail Ortlieb',   N'Senior Business Development Manager',      N'mortlieb@orionconstruction.ca',    N'Hunter', 95, N'High',   N'Apollo and Hunter'),
 (N'Kayla Saunders',    N'Manager of Design and Innovation',         N'ksaunders@orionconstruction.ca',   N'Hunter', 95, N'High',   N'Apollo and Hunter'),
 (N'Marion Love',       N'Senior Project Manager',                   N'mlove@orionconstruction.ca',       N'Hunter', 95, N'High',   N'Apollo and Hunter'),
 (N'Luiza Lima',        N'Director, Marketing',                      N'llima@orionconstruction.ca',       N'Hunter', 95, N'High',   N'Apollo and Hunter'),
 (N'Megan Nolte',       N'Senior Proposal and Marketing Specialist', N'mnolte@orionconstruction.ca',      N'Hunter', 95, N'High',   N'Apollo and Hunter');

UPDATE @c SET
  NormName = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LOWER(LTRIM(RTRIM(Person))),' ',''),'.',''),',',''),'''',''),'-',''),'&',''),'/',''),'(',''),')',''),'+',''),
  NormTitle = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LOWER(LTRIM(RTRIM(Title))),' ',''),'.',''),',',''),'''',''),'-',''),'&',''),'/',''),'(',''),')',''),'+',''),
  PKey = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST(LOWER(LTRIM(RTRIM(Email))) AS VARCHAR(8000))), 2);

MERGE opportunities.IntelPerson WITH (HOLDLOCK) AS T
USING (SELECT * FROM @c) AS S ON T.NaturalKey = S.PKey
WHEN MATCHED THEN UPDATE SET Email = COALESCE(T.Email, S.Email), LastSeenAtUtc = @now, UpdatedAtUtc = @now
WHEN NOT MATCHED THEN INSERT (SourceProviderName, SourceEnrichmentId, SourceConfidence, NaturalKey, FirstSeenAtUtc, LastSeenAtUtc, DisplayName, NormalizedName, Email, EmailSource, EmailConfidence, EmailCheckedAtUtc)
   VALUES (@provider, @enr, S.Conf, S.PKey, @now, @now, S.Person, S.NormName, S.Email, S.ESrc, S.EConf, @now);

UPDATE c SET c.PersonId = p.Id FROM @c c JOIN opportunities.IntelPerson p ON p.NaturalKey = c.PKey;
IF EXISTS (SELECT 1 FROM @c WHERE PersonId IS NULL) THROW 50003, N'385: a person did not resolve', 1;
UPDATE @c SET AffKey = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST(CAST(PersonId AS VARCHAR(20)) + '|' + CAST(@org AS VARCHAR(20)) + '|' + NormTitle AS VARCHAR(8000))), 2);

MERGE opportunities.IntelPersonAffiliation WITH (HOLDLOCK) AS T
USING (SELECT * FROM @c) AS S ON T.NaturalKey = S.AffKey
WHEN MATCHED THEN UPDATE SET LastSeenAtUtc = @now, UpdatedAtUtc = @now
WHEN NOT MATCHED THEN INSERT (SourceProviderName, SourceEnrichmentId, SourceConfidence, NaturalKey, FirstSeenAtUtc, LastSeenAtUtc, IntelPersonId, CanonicalOrgId, Title, IsCurrent, Notes)
   VALUES (@provider, @enr, S.Conf, S.AffKey, @now, @now, S.PersonId, @org, S.Title, 1, S.Notes);

/* Facts */
INSERT INTO opportunities.OrgFact (NaturalKey, CanonicalOrgId, FactType, Body, SourceUrl, SourceRef, ObservedAtUtc, Confidence, CreatedAtUtc, CreatedBy)
SELECT CONVERT(varchar(40), HASHBYTES('SHA1', v.k), 2), @org, v.ft, v.body, v.url, v.ref, @now, v.conf, SYSUTCDATETIME(), @by
FROM (VALUES
 ('28030|deltek|2026-11-30', N'DeltekLink', N'High',
  N'KOR job 31165-01, 7883 199 St, Langley (BC Builds affordable housing): client Edgar Development; Orion Construction associated as GC; architect Keystone Architecture & Planning; owner Township of Langley Housing Trust Society c/o Edgar Equitable Housing Corporation. PM Jason Stuart, fee $65,000, 703.5 h from 14 Jan 2025 to 13 Oct 2026. Deltek contact: Jeremy Paquin, Senior Manager Development. No other Deltek project associates Orion. 30692-06 "Orion Lawsuit" is a Pitt Meadows building named The Orion, not this firm; CRM 894 "Orion 16065 Fraser Hwy" is Bucci''s Fleetwood Orion.',
  CAST(NULL AS NVARCHAR(400)), N'Deltek PR, ClendorProjectAssoc, LD, Contacts read 2026-11-30'),
 ('28030|delivery|2026-11-30', N'DeliveryModel', N'High',
  N'Langley design-builder, GC and CM, founded 2018 by Joshua Gaglardi; HQ 19923 80A Ave #105 Langley, office 834 McCallum Rd #101 Langford. Mostly tilt-up light industrial (Skechers Coastal Heights DC 428,000 sf; Nanak Foods 330,000 sf, both Surrey), plus wood-frame multi-family (Impera, Langford, 131 rentals; 1406 E 28th Ave Vancouver, 6 storeys over parkade) and commercial. Sister developer Astria Properties (boutique industrial) feeds it work. Oct 2024: 80 staff, $1.4B backlog, revenue expected over $200M in 2025 (BC Business). Bench: Director of Estimating, Pre-construction Manager, Manager of Design and Innovation, development team (Apollo, Nov 2026).',
  N'https://bcbusiness.ca/real-estate/entrepreneur-of-the-year-2024-joshua-gaglardi-orion-construction-langley/', N'orionconstruction.ca, BC Business Oct 2024, Apollo, read 2026-11-30'),
 ('28030|warm|2026-11-30', N'WarmChannel', N'Medium',
  N'Live job: KOR is structural engineer on 31165-01 (Jason Stuart) with Orion as GC. Rory Beirne, 30 Nov 2026: Orion is asking KOR to work on a warehouse and hotel in Richmond with modular construction. John Markulin, same day: Orion is GC on one of his Telus CO buildings (Deltek 70063-01 and 70065-01 carry no Orion link; Vancouver permit BP-2025-03233, a Telus CO at 2221 Marstrand Ave, names Orion Commercial Construction - same job not confirmed). Family: Joshua Gaglardi is the nephew of Northland Properties founder Bob Gaglardi; John Bryson (Northland work) has not met him.',
  CAST(NULL AS NVARCHAR(400)), N'Email RE: Orion Construction - experience, 2026-11-30')
) AS v(k, ft, conf, body, url, ref)
WHERE NOT EXISTS (SELECT 1 FROM opportunities.OrgFact f WHERE f.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', v.k), 2));

/* Works: what the org screen shows */
DECLARE @w TABLE (pn NVARCHAR(500), role NVARCHAR(100), yr INT, val DECIMAL(18,2), note NVARCHAR(1000), mpi BIGINT, npn NVARCHAR(500), k CHAR(40));
INSERT @w (pn, role, yr, val, note, mpi) VALUES
 (N'7883 199 St, Langley (BC Builds affordable housing)', N'General contractor', 2025, NULL, N'Client Edgar Development. KOR is structural engineer: Deltek 31165-01, PM Jason Stuart.', 2930),
 (N'Riverport hotel and commercial-industrial, 14111 Entertainment Blvd, Richmond', N'Applicant and design-builder', 2026, NULL, N'124-room 6-storey hotel (modular, per Rory Beirne 30 Nov 2026) and a 2-storey commercial-industrial building with 33 units and rooftop parking, on a 3-lot subdivision of the 5.09 ha cinema site at Steveston Hwy and No. 6 Rd. DP 24-012108, architect Architecture Panel Inc. Development Permit Panel supported it 24 Jun 2026; Council issuance pending.', NULL),
 (N'1406 E 28th Ave, Vancouver', N'General contractor', 2026, 17500000, N'6-storey wood-frame over 1-level concrete parkade, 69 homes and 10 live-work units. BP-2022-03480; stage 2 issued 24 Jul 2026.', NULL),
 (N'TELUS central office, 2221 Marstrand Ave, Vancouver', N'General contractor', 2026, 4967970, N'1-storey post-disaster telecom building with basement. BP-2025-03233, issued 22 May 2026.', NULL),
 (N'Impera, Langford', N'General contractor', 2026, NULL, N'131 rental homes under construction (orionconstruction.ca).', NULL),
 (N'Coastal Heights Distribution Centre, Surrey', N'Design-builder', 2021, NULL, N'428,000 sq ft, Skechers'' first Canadian distribution hub.', NULL),
 (N'Nanak Foods, Surrey', N'Design-builder', 2024, NULL, N'330,000 sq ft automated food processing plant, under construction Oct 2024.', NULL);
UPDATE @w SET npn = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LOWER(LTRIM(RTRIM(pn))),' ',''),'.',''),',',''),'''',''),'-',''),'&',''),'/',''),'(',''),')',''),'+','');
UPDATE @w SET k = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST(CAST(@org AS VARCHAR(20)) + '|' + npn + '|' + LOWER(LTRIM(RTRIM(role))) AS VARCHAR(8000))), 2);

INSERT INTO opportunities.IntelWork (SourceProviderName, SourceEnrichmentId, SourceConfidence, NaturalKey, FirstSeenAtUtc, LastSeenAtUtc, CreatedAtUtc, UpdatedAtUtc, CanonicalOrgId, ProjectName, NormalizedProjectName, Role, YearApprox, EstimatedValueCad, Notes, MajorProjectsInventoryId)
SELECT @provider, @enr, N'High', w.k, @now, @now, @now, @now, @org, w.pn, w.npn, w.role, w.yr, w.val, w.note, w.mpi
FROM @w w WHERE NOT EXISTS (SELECT 1 FROM opportunities.IntelWork x WHERE x.NaturalKey = w.k);

/* Signal */
DECLARE @subj NVARCHAR(400) = N'Riverport hotel and industrial building, 14111 Entertainment Blvd, Richmond';
DECLARE @sk CHAR(40) = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST(CAST(@org AS VARCHAR(20)) + '|projectannounced|' + LEFT(
  REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LOWER(LTRIM(RTRIM(@subj))),' ',''),'.',''),',',''),'''',''),'-',''),'&',''),'/',''),'(',''),')',''),'+',''), 200) AS VARCHAR(8000))), 2);
INSERT INTO opportunities.IntelSignal (SourceProviderName, SourceEnrichmentId, SourceConfidence, NaturalKey, FirstSeenAtUtc, LastSeenAtUtc, CreatedAtUtc, UpdatedAtUtc, CanonicalOrgId, SignalType, Subject, Detail, OccurredAtApprox, SourceUrl)
SELECT @provider, @enr, N'High', @sk, @now, @now, @now, @now, @org, N'ProjectAnnounced', @subj,
       N'Orion is the applicant on DP 24-012108: 124-room 6-storey hotel and 2-storey commercial-industrial building on the Riverport cinema site; Development Permit Panel supported it 24 Jun 2026. Orion asked Rory Beirne about KOR working on it (30 Nov 2026).',
       N'2026-06', N'https://citycouncil.richmond.ca/agendafiles/Open_DPP_7-15-2026.pdf'
WHERE NOT EXISTS (SELECT 1 FROM opportunities.IntelSignal s WHERE s.NaturalKey = @sk);

/* Narratives: the pipeline's own rows, updated in place */
UPDATE opportunities.IntelNarrative SET SourceProviderName = @provider, SourceEnrichmentId = @enr, SourceConfidence = N'High', LastSeenAtUtc = @now, UpdatedAtUtc = @now,
  ParagraphText = N'Orion Construction (registered ORION COMMERCIAL CONSTRUCTION LTD.) is a Langley design-build general contractor founded in 2018 by President Joshua Gaglardi, nephew of Northland Properties founder Bob Gaglardi. About 80 staff, offices in Langley and Langford. Mostly tilt-up light industrial, plus wood-frame multi-family on Vancouver Island and in Vancouver, and commercial work; sister developer Astria Properties. KOR is the structural engineer on 31165-01, 7883 199 St, Langley, where Orion is the GC.'
 WHERE Id = 12897 AND CanonicalOrgId = @org AND NarrativeType = N'Current' AND NaturalKey = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST('28030|current' AS VARCHAR(8000))), 2);
IF @@ROWCOUNT <> 1 THROW 50004, N'385: narrative 12897 not as read', 1;
UPDATE opportunities.IntelNarrative SET SourceProviderName = @provider, SourceEnrichmentId = @enr, SourceConfidence = N'High', LastSeenAtUtc = @now, UpdatedAtUtc = @now,
  ParagraphText = N'Pursue. Orion asked Rory Beirne in Nov 2026 to work on Riverport, 14111 Entertainment Blvd, Richmond: a 124-room six-storey modular hotel and a two-storey commercial-industrial building (DP 24-012108, Architecture Panel Inc.; supported by the Development Permit Panel 24 Jun 2026). Lead with the live 7883 199 St job (Jason Stuart) and KOR''s Langford and Okanagan wood-frame work. Development is run by VP Braden Smith with Jeremy Paquin and Justin Vannpashak; estimating by Estefan Theron.'
 WHERE Id = 12898 AND CanonicalOrgId = @org AND NarrativeType = N'Action' AND NaturalKey = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST('28030|action' AS VARCHAR(8000))), 2);
IF @@ROWCOUNT <> 1 THROW 50005, N'385: narrative 12898 not as read', 1;

/* Correction: the 7883 199 St project rows */
UPDATE opportunities.IntelProject SET UpdatedAtUtc = @now, LastSeenAtUtc = @now,
  Description = N'KOR is the structural engineer: Deltek 31165-01, 7883 199 St, Langley; client Edgar Development, GC Orion Construction, architect Keystone Architecture & Planning; PM Jason Stuart, 703.5 h Jan 2025 to Oct 2026 (Deltek read 30 Nov 2026). Corrects the earlier note that the prime consultant was not identified.',
  KorAngle = N'KOR IS ON IT (31165-01). The reference job for Orion Construction and Edgar Development.'
 WHERE Id IN (857, 4097) AND MajorProjectsInventoryId = 2930 AND Description LIKE N'Prime consultant for Affordable Housing - 7883 199 St.%';
IF @@ROWCOUNT NOT IN (0, 2) THROW 50006, N'385: IntelProject 857/4097 not as read', 1;

/* The pursuit, owned by Rory */
IF NOT EXISTS (SELECT 1 FROM opportunities.CrmEngagements WHERE ExternalSource = N'EmailThread' AND ExternalSourceKey = N'RE Orion Construction - experience|2026-11-30')
    INSERT INTO opportunities.CrmEngagements (Stage, OwnerStaffId, Notes, OpenedAtUtc, CreatedAtUtc, CreatedBy, UpdatedAtUtc, UpdatedBy, BuyerCanonicalOrgId, Region, NextActionDueUtc, NextActionNote, ExternalSource, ExternalSourceKey)
    VALUES (1, N'rbeirne@korstructural.com',
      N'Orion Construction asked Rory about KOR working on a warehouse and a modular hotel in Richmond: Riverport, 14111 Entertainment Blvd (DP 24-012108, 124-room 6-storey hotel + 2-storey commercial-industrial, architect Architecture Panel Inc.). KOR reference: 31165-01, 7883 199 St, Langley, Orion as GC (Jason Stuart).',
      @now, @now, N'ilalonde@korstructural.com (Claude, on Ian''s word)', @now, N'ilalonde@korstructural.com (Claude, on Ian''s word)', @org, N'Vancouver/LowerMainland',
      '2026-12-04T17:00:00-08:00', N'Rory: answer Orion on Riverport; ask who is on the team and when structural is needed. Date set by Claude, change it.',
      N'EmailThread', N'RE Orion Construction - experience|2026-11-30');

/* Read back what the org screen and the CRM read */
SELECT o.Id, o.DisplayName,
 (SELECT COUNT(*) FROM opportunities.IntelNarrative x WHERE x.CanonicalOrgId=o.Id AND x.RetiredAtUtc IS NULL) AS Narratives,
 (SELECT COUNT(*) FROM opportunities.IntelSignal x WHERE x.CanonicalOrgId=o.Id AND x.RetiredAtUtc IS NULL) AS Signals,
 (SELECT COUNT(*) FROM opportunities.IntelWork x WHERE x.CanonicalOrgId=o.Id AND x.RetiredAtUtc IS NULL) AS Works,
 (SELECT COUNT(*) FROM opportunities.IntelPersonAffiliation x WHERE x.CanonicalOrgId=o.Id AND x.RetiredAtUtc IS NULL AND x.IsCurrent=1) AS CurrentPeople,
 (SELECT COUNT(*) FROM opportunities.OrgFact x WHERE x.CanonicalOrgId=o.Id AND x.RetiredAtUtc IS NULL) AS Facts,
 (SELECT COUNT(*) FROM opportunities.CrmEngagements x WHERE x.BuyerCanonicalOrgId=o.Id) AS Engagements
FROM opportunities.CanonicalOrg o WHERE o.Id = @org;
SELECT p.DisplayName, a.Title, p.Email, p.EmailSource FROM opportunities.IntelPersonAffiliation a JOIN opportunities.IntelPerson p ON p.Id = a.IntelPersonId
 WHERE a.CanonicalOrgId = @org AND a.SourceProviderName = @provider ORDER BY p.DisplayName;
SELECT Id, LEFT(KorAngle, 40) AS KorAngle FROM opportunities.IntelProject WHERE Id IN (857, 4097);

COMMIT;

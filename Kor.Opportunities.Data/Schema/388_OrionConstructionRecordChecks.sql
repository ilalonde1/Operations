/*
    KorOpportunitiesDb 388: Orion Construction, what the record checks of 30 Nov 2026 found (board row 8988; Ian: "so fucking
    VERIFY it!!!!" on the dossier's not-verified list). Ledger: docs/dossiers/orion-construction-2026-11-30-claims.md.

    Read on 30 Nov and banked here, org 28030:
    - Titles from the people's OWN email signatures in KOR's filed mail (KorEmailIndex, sender address, last 40 sent each):
      Josh Udell "Project Manager" (40 of 40, Jun-Nov 2026); Jeremy Paquin "Senior Manager, Development" (16 of 20, Jan-Jul 2025);
      Aiden Virani "Director, Multifamily Construction" (2 of 2, Jul 2025; also Castanet Kamloops 14 Jun 2026 and Orion's team
      page as captured 10 Jan 2026); Mike Baloc "Site Superintendent" (17 of 17); Amitoz Kandola "Project Coordinator" (10 of
      10); Josh Teller "General Superintendent" (3 of 3).
    - Paul Bangma: with Orion by May 2021 (City of Surrey lobbyist registry 2021); Orion's own post calls him Pre-Construction
      Manager with over 20 years in construction. The Bird Construction history and "since May 2020" were Apollo alone and are
      removed from the note. Braden Smith: with Integrated Construction on a Surrey file of 1 Oct 2018, with Orion by 2 Jul 2019
      (Surrey lobbyist registry), Director, Development on Orion's site until at least 10 Jan 2026. Cameron Archer: Director of
      Sales and Marketing until at least 10 Jan 2026.
    - Riverport: drawing cover sheet (Richmond DPP package 24 Jun 2026, p.70) lists architect Architecture Panel, civil Centras
      Engineering, geotechnical GeoPacific Consultants, landscape AMR Systems, arborist Greenwood Tree; no structural engineer;
      developer contact Braden Smith. Rezoning report of 15 Aug 2025 (Planning Committee 3 Sep 2025): hotel 6,760 m2, six
      storeys, covenant against kitchens and stratification, Lots 2 and 3 built together; no brand, operator, structure or
      structural engineer. Bylaw 10693: first reading 8 Sep 2025, second and third 17 Nov 2025 (Jeremy Paquin spoke for Orion);
      not adopted, and DP 24-012108 not issued, in any council document posted through the 23 Nov 2026 agenda. The "Holiday Inn"
      on the drawings is the existing neighbour.
    - Orion's request to Rory Beirne is not in KOR's records: tenant compliance search (counts only) found mail with an
      orionconstruction.ca address since 30 Sep 2026 in jmarkulin 97, jstuart 44, lfinnigan 20 and rbeirne 0; no Orion folder
      under M:\Project Opportunities.
    - Court record: BC Supreme Court and Court of Appeal judgment search returned no result for Orion Commercial Construction,
      Orion Construction or Astria Properties (control search worked). WorkSafeBC penalties, Court Services Online and CanLII sit
      behind CAPTCHAs and were not searched by this session.

    Rerunnable: updates by key or exact prior text; the fact by NOT EXISTS.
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
IF @enr IS NULL THROW 50001, N'388: run 385 first', 1;

/* Affiliation notes and confidence, by email */
DECLARE @n TABLE (Email NVARCHAR(200), Conf NVARCHAR(20), Notes NVARCHAR(400));
INSERT @n VALUES
 (N'pbangma@orionconstruction.ca', N'High',   N'Pre-Construction Manager per Orion''s own post (over 20 years in construction). With Orion by May 2021 (City of Surrey lobbyist registry). Email verified by Apollo.'),
 (N'avirani@orionconstruction.ca', N'High',   N'Title from his own email signature (Jul 2025), Castanet Kamloops 14 Jun 2026 and Orion''s team page of Jan 2026. On 220 of KOR''s 7883 199 St emails. Orion''s site: 20 years of multifamily, mixed-use, office and hotel building in Canada and the USA.'),
 (N'judell@orionconstruction.ca',  N'High',   N'Title from his own email signature (40 of 40 emails, Jun-Nov 2026). Orion PM on TELUS Regent (KOR 70063-01, John Markulin); 62 emails.'),
 (N'jpaquin@orionconstruction.ca', N'High',   N'Title from his own email signature (2025) and KOR Deltek contacts. Named contact on Riverport and Orion''s speaker at the 17 Nov 2025 rezoning hearing. On 357 of KOR''s 7883 199 St emails.'),
 (N'bsmith@orionconstruction.ca',  N'High',   N'orionconstruction.ca/team. Developer contact on the Riverport drawing cover sheet. With Integrated Construction in Oct 2018, with Orion by Jul 2019 (Surrey records); Director, Development until at least Jan 2026.'),
 (N'carcher@orionconstruction.ca', N'High',   N'orionconstruction.ca/team. Director of Sales and Marketing until at least Jan 2026. On 216 of KOR''s 7883 199 St emails.');
UPDATE a SET Notes = n.Notes, SourceConfidence = n.Conf, UpdatedAtUtc = @now, LastSeenAtUtc = @now
FROM opportunities.IntelPersonAffiliation a
JOIN opportunities.IntelPerson p ON p.Id = a.IntelPersonId
JOIN @n n ON n.Email = p.Email
WHERE a.CanonicalOrgId = @org AND a.SourceProviderName = @provider AND a.RetiredAtUtc IS NULL;
IF @@ROWCOUNT <> 6 THROW 50002, N'388: expected 6 affiliation rows', 1;
UPDATE opportunities.IntelPerson SET SourceConfidence = N'High', UpdatedAtUtc = @now WHERE Email IN (N'avirani@orionconstruction.ca') AND SourceConfidence <> N'High';

/* Titles read from signatures for three people banked with a placeholder title. Title is part of the affiliation key. */
DECLARE @t TABLE (Email NVARCHAR(200), OldTitle NVARCHAR(200), NewTitle NVARCHAR(200), Notes NVARCHAR(400));
INSERT @t VALUES
 (N'mbaloc@orionconstruction.ca',   N'Superintendent',             N'Site Superintendent',   N'Title from his own email signature (17 of 17 emails, 2026). TELUS Regent (KOR 70063-01); 26 emails.'),
 (N'akandola@orionconstruction.ca', N'Project team, TELUS Regent', N'Project Coordinator',   N'Title from his own email signature (10 of 10 emails, 2026). TELUS Regent (KOR 70063-01).'),
 (N'jteller@orionconstruction.ca',  N'Project team, TELUS Regent', N'General Superintendent', N'Title from his own email signature (3 of 3 emails, Jul 2026). TELUS Regent (KOR 70063-01).');
UPDATE a SET Title = t.NewTitle, Notes = t.Notes, SourceConfidence = N'High', UpdatedAtUtc = @now, LastSeenAtUtc = @now,
       NaturalKey = CONVERT(CHAR(40), HASHBYTES('SHA1', CAST(CAST(a.IntelPersonId AS VARCHAR(20)) + '|' + CAST(@org AS VARCHAR(20)) + '|' +
           REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LOWER(LTRIM(RTRIM(t.NewTitle))),' ',''),'.',''),',',''),'''',''),'-',''),'&',''),'/',''),'(',''),')',''),'+','') AS VARCHAR(8000))), 2)
FROM opportunities.IntelPersonAffiliation a
JOIN opportunities.IntelPerson p ON p.Id = a.IntelPersonId
JOIN @t t ON t.Email = p.Email AND a.Title = t.OldTitle
WHERE a.CanonicalOrgId = @org AND a.SourceProviderName = @provider AND a.RetiredAtUtc IS NULL;
IF (SELECT COUNT(*) FROM opportunities.IntelPersonAffiliation a JOIN opportunities.IntelPerson p ON p.Id = a.IntelPersonId JOIN @t t ON t.Email = p.Email AND a.Title = t.NewTitle WHERE a.CanonicalOrgId = @org AND a.RetiredAtUtc IS NULL) <> 3
    THROW 50003, N'388: the three signature titles are not all in place', 1;

/* Riverport fact: the design team, the status, and what the file does not say */
INSERT INTO opportunities.OrgFact (NaturalKey, CanonicalOrgId, FactType, Body, SourceUrl, SourceRef, ObservedAtUtc, Confidence, CreatedAtUtc, CreatedBy)
SELECT CONVERT(varchar(40), HASHBYTES('SHA1', '28030|riverport|2026-11-30|v2'), 2), @org, N'DeliveryModel',
  N'Riverport, 14111 Entertainment Blvd, Richmond (Orion job no. 22-019): Orion Commercial Construction is Owner''s Representative and Construction Manager for 14111 Entertainment Blvd. Investments Ltd. (directors Rajeev Nijjar, Bhupinder Nijjar, Jagraj Sandhu); contacts Jeremy Paquin (city file, and Orion''s speaker at the hearing) and Braden Smith (drawing cover sheet). Lot 2: 2-storey, 33-unit commercial-industrial building, largely tilt-up, rooftop parking. Lot 3: 6-storey, 124-room hotel, 6,760 m2, EIFS with brick base, covenant against kitchens and stratification; both built together. Design team on the cover sheet: Architecture Panel Inc. (Ruchir Dhall), Centras Engineering (civil), GeoPacific Consultants (geotechnical), AMR Systems (landscape), Greenwood Tree (arborist); NO structural engineer listed, though the applicant said structural design was under way by a professional engineer (Jun 2026). Hotel brand, operator, structural system and any modular supplier are in none of: the rezoning report (15 Aug 2025), the permit report (1 Jun 2026), the project brief, the drawings, or press. Status: RZ and DP filed 12 Apr 2024; Bylaw 10693 first reading 8 Sep 2025, third 17 Nov 2025; permit panel 24 Jun 2026; bylaw not adopted and permit not issued in any council document posted through 23 Nov 2026. Building permit waits on upgrades to the private sanitary system (Bluestem Utilities).',
  N'https://citycouncil.richmond.ca/agendafiles/Open_DPP_6-24-2026.pdf', N'Richmond DPP package 24 Jun 2026 pp.48-70; Planning Committee package 3 Sep 2025 pp.8-58; council minutes and agendas to 23 Nov 2026', @now, N'High', SYSUTCDATETIME(), @by
WHERE NOT EXISTS (SELECT 1 FROM opportunities.OrgFact WHERE NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', '28030|riverport|2026-11-30|v2'), 2));
UPDATE o SET SupersededByFactId = n.Id, RetiredAtUtc = @now, RetiredReason = N'Superseded by the fuller Riverport fact (migration 388)'
FROM opportunities.OrgFact o
JOIN opportunities.OrgFact n ON n.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', '28030|riverport|2026-11-30|v2'), 2)
WHERE o.CanonicalOrgId = @org AND o.FactType = N'DeliveryModel' AND o.RetiredAtUtc IS NULL
  AND o.NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', '28030|riverport|2026-11-30'), 2);

/* Record checks: what was searched and what came back */
INSERT INTO opportunities.OrgFact (NaturalKey, CanonicalOrgId, FactType, Body, SourceRef, ObservedAtUtc, Confidence, CreatedAtUtc, CreatedBy)
SELECT CONVERT(varchar(40), HASHBYTES('SHA1', '28030|risk|2026-11-30'), 2), @org, N'RiskNote',
  N'Record checks, 30 Nov 2026. BC Supreme Court and Court of Appeal published judgments: no result for "Orion Commercial Construction", "Orion Construction" or "Astria Properties" (a control search returned results). News search (Richmond News, Western Investor, Journal of Commerce and general web): no lien, lawsuit, stop-work order or site incident reported. NOT searched by this session because each sits behind a CAPTCHA: WorkSafeBC penalty summaries, Court Services Online civil filings, CanLII. Orion''s request to Rory Beirne about a Richmond warehouse and modular hotel is not in KOR''s records: no Orion mail in his mailbox since 30 Sep 2026 (tenant search, counts only) and no pursuit folder.',
  N'bccourts.ca judgment search; tenant compliance search Orion-to-KOR-20261130-161806; M:\Project Opportunities read 30 Nov 2026', @now, N'Medium', SYSUTCDATETIME(), @by
WHERE NOT EXISTS (SELECT 1 FROM opportunities.OrgFact WHERE NaturalKey = CONVERT(varchar(40), HASHBYTES('SHA1', '28030|risk|2026-11-30'), 2));

/* Riverport work note */
UPDATE opportunities.IntelWork SET UpdatedAtUtc = @now, LastSeenAtUtc = @now,
  Notes = N'124-room 6-storey hotel, 6,760 m2 (modular per Rory Beirne 30 Nov 2026; not stated in any city document) and a 2-storey, 33-unit tilt-up commercial-industrial building with rooftop parking, on a 3-lot subdivision of the 5.09 ha cinema site; both built together. Owner 14111 Entertainment Blvd. Investments Ltd.; Orion is owner''s representative and construction manager (Jeremy Paquin, Braden Smith). Architect Architecture Panel Inc.; civil Centras; geotechnical GeoPacific; no structural engineer listed. Panel support 24 Jun 2026; rezoning not adopted and permit not issued as of 23 Nov 2026.'
 WHERE CanonicalOrgId = @org AND ProjectName = N'Riverport hotel and commercial-industrial, 14111 Entertainment Blvd, Richmond' AND RetiredAtUtc IS NULL;
IF @@ROWCOUNT <> 1 THROW 50004, N'388: Riverport work row not found', 1;

SELECT (SELECT COUNT(*) FROM opportunities.OrgFact WHERE CanonicalOrgId=@org AND RetiredAtUtc IS NULL) LiveFacts,
       (SELECT COUNT(*) FROM opportunities.IntelPersonAffiliation WHERE CanonicalOrgId=@org AND RetiredAtUtc IS NULL AND IsCurrent=1) CurrentPeople,
       (SELECT COUNT(*) FROM opportunities.IntelPersonAffiliation WHERE CanonicalOrgId=@org AND RetiredAtUtc IS NULL AND (Notes LIKE N'%Bird Construction%' OR Notes LIKE N'%confidence low%' OR Title LIKE N'Project team%')) LeftUnverified;
SELECT p.DisplayName, a.Title, a.SourceConfidence FROM opportunities.IntelPersonAffiliation a JOIN opportunities.IntelPerson p ON p.Id=a.IntelPersonId
 WHERE a.CanonicalOrgId=@org AND a.RetiredAtUtc IS NULL AND (a.Title LIKE N'Project team%' OR a.SourceConfidence <> N'High');

COMMIT;

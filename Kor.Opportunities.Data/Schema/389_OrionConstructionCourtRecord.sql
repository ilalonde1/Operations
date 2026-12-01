/*
    KorOpportunitiesDb 389: Orion Construction's court and safety record (board row 8988; Ian 30 Nov 2026: "Update dossier with
    these legal cases though. Kinda shows a pattern???"). Ledger: docs/dossiers/orion-construction-2026-11-30-claims.md.

    Ian ran the two CAPTCHA searches at a browser on 30 Nov 2026:
    - Court Services Online, civil search by organisation "Orion Commercial Construction": 10 of 10 files, read from his
      screenshot (Screenshot 2026-11-30 170953.png). Parties, court, file number and dates only; the nature of each claim is
      not on the list. Not searched under "Orion Construction" or for Astria Properties.
    - WorkSafeBC penalty summaries, Company "Orion": nothing found.
    CanLII was not searched. South Street Development Group is a KOR client in Deltek (3 dormant jobs); that "South Street
    (4 Road) Limited Partnership" is the same group is a name match only.

    Supersedes the RiskNote of 388, which said those searches had not been made. Rerunnable.
*/
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRAN;

DECLARE @org BIGINT = 28030;
DECLARE @by NVARCHAR(100) = N'BrainDecompose-2026-11-30';
DECLARE @now DATETIMEOFFSET = SYSDATETIMEOFFSET();
DECLARE @oldk VARCHAR(40) = CONVERT(varchar(40), HASHBYTES('SHA1', '28030|risk|2026-11-30'), 2);
DECLARE @newk VARCHAR(40) = CONVERT(varchar(40), HASHBYTES('SHA1', '28030|risk|2026-11-30|v2'), 2);
IF NOT EXISTS (SELECT 1 FROM opportunities.OrgFact WHERE CanonicalOrgId = @org AND NaturalKey = @oldk) THROW 50001, N'389: run 388 first', 1;

INSERT INTO opportunities.OrgFact (NaturalKey, CanonicalOrgId, FactType, Body, SourceUrl, SourceRef, ObservedAtUtc, Confidence, CreatedAtUtc, CreatedBy)
SELECT @newk, @org, N'RiskNote',
  N'Court Services Online lists 10 civil files naming Orion Commercial Construction Ltd. (searched 30 Nov 2026; parties and dates only, nature of claims not shown). Orion is PLAINTIFF in 5, all BC Supreme Court, Vancouver: 254321 v Lodam Construction Ltd. (9 Jun 2025); 255444 v NCSS Holdings Ltd. (21 Jul 2025); 255533 v Maddalozzo, Brittany (23 Jul 2025); 264333 v Rooted Properties Ltd. (10 Jun 2026); 267824 v South Street (4 Road) Limited Partnership (21 Oct 2026). DEFENDANT in 3: 90201 Seaforth Systems Ltd. (Provincial Small Claims, Surrey, 12 Jul 2023); 257329 Dhami, Jaswinder (Supreme, New Westminster, 1 Apr 2025); 268781 1563861 B.C. Ltd. (Supreme, Vancouver, 23 Nov 2026). Also a party to 268369 Herman, Samuel v City of Vancouver (9 Nov 2026) and to 244361 (Supreme, Vancouver, 28 Jun 2024, parties not listed). 8 of 10 opened since Apr 2025, 3 since 21 Oct 2026. No published BC Supreme Court or Court of Appeal judgment names Orion or Astria Properties. WorkSafeBC penalty search for "Orion": nothing found. News: no lien, stop-work order or site incident reported. CanLII not searched. South Street (4 Road) LP shares a name with KOR client South Street Development Group (3 dormant jobs); not confirmed as the same group. Before pricing Riverport: settle whether KOR''s client is the owner or Orion, and get scope and payment terms signed.',
  N'https://justice.gov.bc.ca/cso/esearch/civil/partySearch.do', N'CSO search and WorkSafeBC search run by Ian Lalonde 30 Nov 2026 (screenshot 170953); bccourts.ca judgment search', @now, N'High', SYSUTCDATETIME(), @by
WHERE NOT EXISTS (SELECT 1 FROM opportunities.OrgFact WHERE NaturalKey = @newk);

UPDATE o SET SupersededByFactId = n.Id, RetiredAtUtc = @now, RetiredReason = N'The CAPTCHA searches were run by Ian on 30 Nov; superseded by the court record (migration 389)'
FROM opportunities.OrgFact o JOIN opportunities.OrgFact n ON n.NaturalKey = @newk
WHERE o.CanonicalOrgId = @org AND o.NaturalKey = @oldk AND o.FactType = N'RiskNote' AND o.RetiredAtUtc IS NULL;
IF EXISTS (SELECT 1 FROM opportunities.OrgFact WHERE NaturalKey = @oldk AND RetiredAtUtc IS NULL) THROW 50002, N'389: the 388 risk note is still live', 1;

/* The org screen's Action paragraph carries the same warning, in place on the pipeline's key */
UPDATE opportunities.IntelNarrative SET LastSeenAtUtc = @now, UpdatedAtUtc = @now,
  ParagraphText = ParagraphText + N' Court record: 10 civil files name Orion on Court Services Online, 8 opened since April 2025, 5 started by Orion; settle who KOR''s client is and get scope and payment terms signed before work starts.'
 WHERE Id = 12898 AND CanonicalOrgId = @org AND NarrativeType = N'Action' AND ParagraphText NOT LIKE N'%Court record:%';

SELECT (SELECT COUNT(*) FROM opportunities.OrgFact WHERE CanonicalOrgId=@org AND RetiredAtUtc IS NULL) LiveFacts,
       (SELECT COUNT(*) FROM opportunities.OrgFact WHERE CanonicalOrgId=@org AND RetiredAtUtc IS NULL AND FactType=N'RiskNote') LiveRiskNotes;

COMMIT;

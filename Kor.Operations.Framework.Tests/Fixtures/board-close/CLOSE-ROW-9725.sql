-- Plan item C7 (Ian 25 Dec #161321; 26 Dec #162173 "do as you recommend"): row 9725 closed by the Framework lead.
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRAN;
IF (SELECT COUNT(*) FROM KorStandards.oversight.Commitment WHERE Id = 9725 AND State = N'open') <> 1
    THROW 50001, 'row 9725 is not open', 1;
UPDATE KorStandards.oversight.Commitment
SET State = N'done',
    Evidence = CONCAT(ISNULL(Evidence + N' | ', N''), N'Closed 26 Dec 16:58 by the Framework lead (session e40d5064), plan item C7. (1) LIVE: Operations origin/develop 6ca4ac34, b8ea07de (reviews 6951, 6952 approve); kor 1.0.0+b8ea07de installed (5 replaced, 43 unchanged, hash-verified; KOR-210/302N free). kor record refuses a capability/absence claim unless the source is git: (decision and query: allowed), new and restate paths (Enforce/CapabilityClaimGuard.cs). MustRefuse: #151047 text as a new record refused live naming row 9725, 0 rows written; MustAllow #151597 text + 3 real git-sourced records: CapabilityClaimGuardTests 28 of 28. Dry run 19-26 Dec: 4 of 708 refused, 3 right 1 wrong (under a third). Full suite 4583 of 4588 (5 known red). (2) SWEEP lanes/2026-12-26/SWEEP-C7.md: 128 of 3170 current records carry such a claim with no git source; judged confirm 39, supersede 12, withdraw 11, not checked 66 (external facts). Applied 10 of 22 after re-reading each record and its file:line (8 corrections recorded same-lane #162498-#162505; 3 withdrawn); 12 left on the lead''s ruling: 2 large index/deck records lose true content under a one-line successor, 2 rest on run-only or unmerged proof, 8 were rule misfires with true content. Read back by the lead 16:57. (3) kor recheck <id> supersede --by <id> for non-git records: #151047 superseded by #162464 (git BridgeExec.Structure.cs, slope_arrow :339-357); recall no longer returns #151047. Its wall-opening half is carried by board row 9661. Review minors (7, usage text, --by on withdraw, regex wording, query: passes unchecked, unmasked refusal text, temp file, no record-claims test) go to plan item D9. Findings #162488; briefs BRIEF-C7-STALE-CANNOT.md, BRIEF-C7-INSTALL-APPLY.md.'),
    UpdatedAtUtc = SYSDATETIMEOFFSET(), ClosedAtUtc = SYSDATETIMEOFFSET()
WHERE Id = 9725 AND State = N'open';
COMMIT;
SELECT Id, State, ClosedAtUtc FROM KorStandards.oversight.Commitment WHERE Id = 9725;

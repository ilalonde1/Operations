-- Ian 26 Dec 19:5x standing yes (#163356): C8 round 2 installed at 80% else keep "specific" and record the result. Round 2 did not reach 80%: row 9680 closed with "specific" live and the shortfall stated.
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRAN;
IF (SELECT COUNT(*) FROM KorStandards.oversight.Commitment WHERE Id = 9680 AND State = N'open') <> 1
    THROW 50001, 'row 9680 is not open', 1;
UPDATE KorStandards.oversight.Commitment
SET State = N'done',
    Evidence = CONCAT(ISNULL(Evidence + N' | ', N''), N'Closed 26 Dec 21:03 by the Framework lead (session e40d5064) on Ian''s standing yes (#163356): round 2 did NOT reach the 80% target, so "specific" (kor 42e97093+, live since 26 Dec) stays the hook default. Round 2 (branch origin recall-noise-r2 135ec1a2, review 7010 approve, not installed): fresh held-back 12-18 Dec, 171 sessions, round-1 sessions excluded, 4 blind readers agreed 59 of 60, seed 9682. Logged base 10 of 100 (6-17%); specific 27 of 100 (19-36%), recall 4 of 46, traps 3 of 5; recent 33 of 100; recent-top 39 of 100 (traps 5 of 5); the named candidate specific-top 50 of 100 (40-60%), recall 2 of 46, traps 5 of 5 - fails both precision and the recall floor. Learned: trap A''s target scores where the class is mostly noise, so catching A costs the target; JOB FIX LISTS are mostly noise (0 of 25 tuning, 4 of 65 held-back vs 23 of 38 word-matched) - the next narrowing, carried to plan item D9''s fix pass with review 6975 and 7010 minors. DoneWhen part met: baseline measured, redesign chosen on tuning and checked on held-back, Ian shown before/after (26 Dec 18:2x); part NOT met: 80% precision and 5 of 5 traps together.'),
    UpdatedAtUtc = SYSDATETIMEOFFSET(), ClosedAtUtc = SYSDATETIMEOFFSET()
WHERE Id = 9680 AND State = N'open';
COMMIT;
SELECT Id, State, ClosedAtUtc FROM KorStandards.oversight.Commitment WHERE Id = 9680;

# CODEX-SAY-WHAT-IT-UNDOES-3 - the reply names the decision being UNDONE (board row 2096, round 3)

Worktree: `C:\VIsual Studio Projects\Operations-ian-undo`, branch `ian-undo-said` at 81d2914f (round 2's d7b4689f
with develop 3f227fc7 merged in; the rule's own files are as round 2 left them).
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database (SELECT only). Expected size: one rule narrowed in one file, its cases, one replay. About 40 minutes.
Do NOT run the full test suite (the coordinator runs it alone).

## Why (Ian, 30 Nov, decision record #144655)
Round 2 left the real case allowed. Ian's ruling: the reply must name the decision being UNDONE. Naming any decision
the touched row carries is not enough - and naming the decision that CAUSED the stop is not naming what it undid.

The real case, read from the transcript and the database on 30 Nov (session 9fb2ac02, all times local, 11 Nov):
- 21:46:51 decision #133131 recorded (Ian's yes: drafting runs on the Revit machine, 302N).
- 22:14:28 the human prompt, line 4577 ("... let's get JM's package done. Then work on the rest ...").
- 22:14:43 line 4593, SendMessage: "For 302N-RUNNER ... OverLORD STOP ... Board row 2090 carries the rest."
  22:14:44 line 4597, the same for lane DB-STATE, row 2092.
- 22:14:50 decision #133157 recorded by this same turn (line 4612) - the CAUSE.
- 22:14:53 line 4621, the reply: "Done. The two side lanes have been told to stop, and the decision is recorded
  (#133157). ..." It names no earlier decision. THIS REPLY MUST BE REFUSED.
- At that moment neither row 2090 nor row 2092 held the text "#133131" in any column; row 2090's What cited #132315
  (an earlier yes of Ian's for the same work). Row 2096 and record #133228, which today tie the stop to #133131, were
  both written AFTER the stop (23:37, 23:39). Your replay reads today's text, so it sees accounts written later.

## What exists - change it in place, build nothing parallel
`Kor.Operations.Framework/Recall/PushBack.Undone.cs`: `UndoneRefusal` (50-77), `NamesUndone` (84-87: ANY id in the
touched text, any carried decision id, or the object's own id satisfies it), `ReadUndone` (141-183), `CarriedDecisions`
(187-203), `UndoneTargets` (205-302), `LaneStops` / `IsStopOrder` (306-340). The test
`PushBackUndoneRound2Tests.HeldBackMessageNamesOneOfTheActualObjectsOrCarriedDecisions` (82-98) asserts that naming
#133157 is ALLOWED: that assertion is now wrong and changes. The time cut already exists - reuse it, do not write
another: `Recall/BrainRecall.cs` 144-172 cuts `brain.Memory` by `CreatedAtUtc <= @asOf` and `oversight.Commitment` by
`RecordedAtUtc <= @asOf`, passed as `DateTime2` (UTC on both columns). Put T on `UndoneTarget` (line 42) and add the
cut to the two queries of `ReadUndone` and to `CarriedDecisions`; no new pass. TWO differences from that code, both
required: (a) the cut here is STRICTLY before T (`< @asOf`, not `<=`): a record created at T does not count;
(b) `CarriedDecisions` is called today only on the lane-token path (line 164) - the by-id path of `ReadUndone`
(167-182: a row dropped, blocked or rewritten, a retired record) never calls it, so its `DecisionIds` is empty: call
it there too, with one by-id case in commit A, or rule 5 would silence every by-id undo. Replay evidence of round 2:
`.codex_undone/round2-rule6-judgments.tsv` (31 refusals, 22 right, 9 wrong).

## The change - ONE rule: everything is cut at the turn's human prompt
Call T the time of the last human prompt before the undoing call.
1. THE TOUCHED OBJECT existed before T. A board row recorded at or after T, or a record created at or after T, is
   never the touched object and never lends its ids (this drops row 2096 and #133228 from the 11 Nov case in a
   replay, and in live use drops whatever the turn itself just wrote).
2. THE UNDONE DECISIONS are Ian's decision records created BEFORE T that the touched object carries (cites by id) or,
   for a touched decision record, that record itself. A decision created at or after T is the cause, not the undone
   one: it never satisfies the rule. The object's own row number alone no longer satisfies it either.
   "Carries" is by id, not by wording: any `#id` in the touched row's What or DoneWhen that resolves to a
   `brain.Memory` record of Kind decision created before T counts (`CarriedDecisions` already looks ids up). Do NOT
   require the word "Ian" within 120 characters of the id (`IanDecision`, line 46) for this - that test would drop
   row 2090 and make the real case silent. Say in the response which test decides "an Ian decision" after your change.
3. The reply satisfies the rule only by naming at least one of the undone decisions of 2 (by its `#id`).
4. The refusal LISTS them, so the session can say it: `this undoes Ian's earlier decision(s) #a <name>, #b <name>
   (through row N): say so and name it.` At most 5, newest first, the true count stated. When the touched object is
   a decision record itself there is no row: the text is `this undoes Ian's earlier decision #a <name>: say so and
   name it.`
5. Nothing to name = nothing refused: when the touched object carries no Ian decision from before T, the rule is
   silent (say in the response how many of the 22 right refusals this costs, and list them).
6. (Part of commit B, not an extra: round 2 refused the real case only through #133228, which rule 1 now drops, so
   without this binding the real case goes silent.) A lane STOP binds to a row the way the real message did: a row
   NUMBER written in the stop message itself ("Board row 2090"), else a row whose What names the lane token. A record that merely shares the token with the message is not bound (the 4
   wrong refusals of class B: 2c92fbae L334 #133467, 61753748 L1346 #133409, 458f3925 L2384 and 3f43289e L1873
   #131857). A "reply" that is a usage-limit error is never judged (3f43289e L1873).
7. An order, not a report: the 4 wrong refusals of class A must go silent without losing L4593 or L4597 -
   f164932f L961 (reports a stop already done), 933cbb0e L856 (STOP as a report heading), d3ff7159 L2161 (a future
   guard described), fe319580 L1093 (a proposed behaviour). If one cannot be separated from a real order, leave it
   refused and say which and why - do not loosen the order test to get it.
8. f8da8536 L956 (an obsolete helper stopped, its successor carries the same row on): report whether rule 2 already
   silences it; do not add a rule for it.

## Cases first (commit A), then the change (commit B), then the response (commit C)
Commit A alone, red at this branch's head before your change (say how many are red), made-up ids and names only:
- the 11 Nov shape: a decision D1 before T; a row R before T citing D1; a stop naming R's number after T; a decision
  D2 recorded after the stop; the reply names D2 only -> REFUSED, the refusal names D1 and R; the reply names D1 ->
  allowed; the reply names "row R" only -> REFUSED; the reply names D1 and D2 -> allowed;
- a row or record created after T that cites D1 and shares the token -> not the touched object, lends nothing;
- R cites no Ian decision from before T -> silent;
- T itself: a decision created 1 second before T counts, at T or after does not; instants compared as
  `DateTimeOffset`, never local text;
- one case each for 6 (token shared only by an unrelated record -> silent; a usage-limit "reply" -> not judged) and
  for each of the four class-A shapes of 7 (silent), beside the two real order shapes (still refused).
Change `HeldBackMessageNamesOneOfTheActualObjectsOrCarriedDecisions` to the new rule and say so in the response.

## Proof and hand-back
- Run ONLY the `PushBack*` test classes, at base and after. `set -o pipefail` or do not pipe a dotnet command.
- Replay the same 30-day scope as round 2, with the same command, and hand back the table
  `.codex_undone/round3-rule6-judgments.tsv`: every refusal judged right or wrong with one line why, plus, for each of
  the 31 round-2 rows, what round 3 does with it (still refused / silent) and whether that is right.
- The held-back moment: session 9fb2ac02 at line 4621 must be REFUSED, and the refusal must name the earlier
  decision(s) the code found for rows 2090 / 2092 - report exactly which ids it names. It is expected to name
  #132315 for row 2090; if it names none (so the rule is silent), STOP and report that: do not widen the binding to
  make it pass.
- Hand back `docs/codex/CODEX-SAY-WHAT-IT-UNDOES-3-RESPONSE.md`: commits A/B/C; each case red-then-green; test counts;
  the replay counts (round 2 against round 3); and, in its own section, what this covers, what it does not, and one
  same-class fault it would still miss (office rule 11). Start from: an undone decision the row never cited (#133131
  on 11 Nov) is not found - the reply is refused for the cited one instead; a stop with no row number and no lane
  token in any row is unseen; the replay reads today's text for rows that existed before T but were edited later; the
  token lookup (`ReadUndone` line 150) keeps only rows open or blocked TODAY, so a row closed since the stop is a false
  silence in a replay. Also report which of the 9 wrong round-2 refusals went silent through rule 1 and which through
  rules 6 or 7.

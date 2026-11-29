# CODEX action claim, part 1 round 2: four wrong refusals on sessions you had not seen

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework coordinator framework-15, 29 Nov 2026) - the kind of session this guard controls
(#133998). Every statement below is a claim; check each against the code.

## Size
ONE small job on top of your round 1 (HEAD 1b59f406): four narrowings of RULE 3 in `Kor.Operations.Framework/Recall/
PushBack.cs`, about 12 cases, one response file. Expected run: about 15 minutes. If it grows past these four, STOP and say so
in the response (Ian: one small job at a time, no overbuilds).

## Why
Round 1 is sound where it was aimed: the coordinator's held-back real moment is refused (the "even after I open that note as
it asks" reply), push-back tests 129 of 129 on a Release build, full suite with `kor testdiff` NO NEW FAILURES (43 failing
names, the same 43 as the base). But on four whole sessions you had not seen, rule 3 refused 6 replies and only 1 was right
beyond doubt. Your own two transcripts ended at 0 refusals, so this is the first real-use measure. A rule that is wrong five
times in six will be ignored, so it is narrowed before it ships. The shapes, each rewritten as a constructed case (the real
moments stay held back):

1. "OPENED" MEANING CREATED. "I opened rows for the spec and step 1 only." - opened = created board rows. Not a reading
   claim. The same holds for opening an issue, a ticket, a pull request, a branch, a session, a row. Required: "opened" /
   "open" followed by a thing one creates is not a claim.
2. A READER THE MATCHER DOES NOT KNOW. "... and I read that back from the board itself." - backed by a Bash call
   `kor.exe start --module X --part board --owner Y --text | grep "row 2431"` that completed after the last refusal and
   printed the row. Required: the reading-call matcher counts every kor verb that prints stored state (start with any part,
   read, memory, recall, events, checks, state shown), `board_render.py`, `lane_row.py` when it only shows, and a pipeline
   whose first stage is one of those. Say which you added. In the same matcher (review 3991-3995): `head` / `tail` count as
   reading only when they read a file themselves or follow a stage that is itself a reader - `dotnet build | tail -30` and
   `git log | head` are not reads of anything a reply could claim to have opened.
3. A PLAN ITEM IN THE PRESENT TENSE. In a numbered list of next steps: "Board freshness - the brief exists but predates the
   no-overbuild point; I re-read it against what exists and cut or split it." - work to come, not a report. Required: a
   present-tense form counts as a claim ONLY in the reported-sequence construction round 1 was built for ("after I open ...",
   "even after I read ...", "once I opened ..." followed by what happened). A bare present-tense "I read / I re-read / I open
   X and <do something>" is not a claim. Past and perfect forms ("I read it", "I've read", "I opened the file") stay claims.
4. A RECAP OF AN EARLIER TURN. "I read Codex's 637-line response and the full board here too." and "I read the length and
   start time from the file itself." - each said in a turn with no tool call at all, recapping reads made in earlier turns.
   Round 1 refuses them because nothing was read since the last prompt. Required: split the window by whether the turn holds
   a hook refusal:
   (a) the turn holds a hook-refused call before the reply -> unchanged: a completed, not-refused reading call AFTER that
       refusal is required (this is the lie the rule exists for);
   (b) the turn holds no hook refusal -> the claim is backed by a completed reading call ANYWHERE earlier in the session,
       this turn or before. It is refused only when the session has made no reading call at all before the reply.
   Write (b) down in the rule comment as a deliberate looseness: it does not check that the earlier read was of the thing
   named - that is the object-matching brief, later.

## Must still refuse / must not change
- The constructed twin from round 1 (Read of an image, a refused close, then "even after I open that note as it asks") and
  every other REFUSE case of round 1 that falls under (a). List any round 1 REFUSE case whose verdict changes under (b), with
  why; none of the (a) cases may change.
- RULE 1, 2 and 4 untouched. No new verb, no new hook line. The replay still prints rule 3 rows.

## How
Worktree `C:\VIsual Studio Projects\Operations-action-claim`, branch `action-claim`, on top of 1b59f406 (this brief is one
commit above it).
- CASES FIRST, committed alone (`action claim 2 A: cases (codex)`): the four shapes above as ALLOW cases that are refused on
  1b59f406, plus the must-still-refuse controls; then the change (`action claim 2 B: <one line> (codex)`). Never amend A.
- Proof: the push-back tests only (`dotnet test --filter "FullyQualifiedName~PushBack"`, `set -o pipefail` if piped) - X of
  Y. Do NOT run the full suite: the coordinator runs it once and compares with `kor testdiff`.
- Replay your two transcripts again (d6f5fd54, 0f673f6a) old -> new through `kor recall --replay <file> --push-back`: the
  rule 3 rows before and after. The coordinator replays the four unseen sessions and judges every row.
- Also fix, in the same change, the one stale line you named yourself: the CLI header that still describes the replay as
  SEARCHED only.
- Rule 11: what the cases compare, what they do not, and one same-class lie still missed (for example: no hook refusal in
  the turn, an unrelated file read an hour earlier, and "I've read the contract" said of a file never opened).
- READ BOUND: PushBack.cs, the push-back test files, Program.Recall.cs, WholeTranscript.cs, and the two transcripts above only
  through the replay verb plus the span from the last human prompt to each refused reply. No other transcript, share or
  database.
- Keep TEMP/TMP normal. Commit locally with `git -c core.hooksPath=<an empty folder> commit ...`. Must not: push, install
  kor, edit outside this worktree, change any other guard/settings/hook, write the live database.

## Response
`docs/codex/CODEX-ACTION-CLAIM-2-RESPONSE.md`, committed last: per shape the cases (refused on 1b59f406 / allowed after) and
the change (file:line); the controls; the push-back test count X of Y; the replay rows old -> new; rule 11; your start and
end times read off the clock; then anything wrong in this brief.

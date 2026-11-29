# CODEX kor whole, round 7: one statement, one flag - re-reading a result must not add a second copy

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework coordinator framework-15, 29 Nov 2026) - the kind of session this gate checks
(#133998). Treat every statement as a claim; check each against the code and the transcript named below.

## Size
ONE small job: two narrow changes in `Kor.Operations.Framework/Whole/WholeGate.cs`, about 12 cases, one response file.
Expected run: about 15 minutes (rounds 6 and 6.2 took 12 minutes each by your own clock). If it grows past these two
changes, STOP and say so in the response (Ian: one small job at a time, no overbuilds).

## Why
On 29 Nov the Operations lead could not close its board rows for a release. One of the flags was a sentence in a code
review's summary ("... Not checked: V34.zip on the share, test runs, git history claims, and e..."). To open it, the session
printed the review log again - and the gate added the SAME sentence as a second flag, so the count went from 3 to 4
(GuardRefusal 12415 then 12416). The more a session looks, the more it owes. The coordinator's own session hit the same
shape twice with a plan reviewer's output. Two causes, both read in the code by the coordinator:
1. Nothing stops a hole being added twice. `WholeLedger` adds every reading of a completed call (`_flags.Add`, WholeGate.cs
   :1204 for counts; holes are added in the same pass) with no test for a hole whose key is already in the ledger. Round 6.2
   solved this for ONE kind of hole - a named record read cut (one open hole per record, :1163-1171) - and for nothing else.
2. `IsReview` (:656-657) recognises `kor_review.py` and `plan_review.py`. The plan reviewer's script is
   `plan_review_guard.py`, which that pattern does not match, so its output gets none of the review handling.
Searched before writing (29 Nov): `rg -il 'same key|duplicate flag|second copy|one hole'` over the 14 kor whole brief and
response files in docs/codex - 3 files hit, none about a hole added twice (round 3's hit is a test-count line; rounds 6 and
6.2 are the record-read rule above).

## What does NOT change (the coordinator's decision - do not widen it)
A reviewer's own statement that it left something unchecked STAYS a hole. That is the gate doing its job: the session must
tell Ian what the review did not cover, once, with a `NOT CHECKED:` line. This round only stops the same statement being
charged twice, and gives the plan reviewer's output the review handling `kor_review.py` already gets.

## Change 1 - one statement, one hole
When a completed call prints a HOLE (the out-of-scope / not-checked / not-opened family, `R.Hole`) whose key is the same
text as a hole already in the ledger from an EARLIER call of this session:
- add no second flag;
- if the existing hole is already accounted (a `NOT CHECKED:` / `NOT OPENED:` line named it), it stays accounted - printing
  the sentence again must not reopen it;
- if it is still open, it stays one open hole (renew its window the way round 6.2 renews a record hole, so a door in the
  current turn still sees it).
"Same text" = the keys are equal after trimming and collapsing whitespace, ignoring case; say in the response what you do
when one key is a cut-down form of the other: a printed hole's key is the window of text around the phrase (:326-328) and
a brief-written hole's key is clipped to 160 (:351), so two copies of one sentence can differ at their edges - check, do
not assume (review 4028 corrected this pointer; the coordinator's first one, :291, was the ratio-key comment). Counts and failures (`!R.Hole`) are NOT in
this change: a check re-run that prints the same failing count again is a fresh result and keeps today's rules.

## Change 2 - the plan reviewer is a reviewer
`IsReview` also matches `plan_review_guard.py` (quoted or bare path, as the others). In its output, the guard's own
settle line - `SETTLED BY THE GUARD: the answer says '<words>' about its own search, ...` - quotes the reviewer's words to
explain a verdict; the quoted words are not a hole of their own. Nothing else about review handling changes.

## Cases (first, red on the base)
- Given, real: session b29f5df2 (Operations lead, 29 Nov), transcript `C:\Users\ilalonde\.claude\projects\
  C--VIsual-Studio-Projects-Operations\b29f5df2-*.jsonl` (1,426 lines when read 29 Nov): the review summary line arrives at
  L929; the session prints its review log again at L1368 (`cat .../review.log`); the board close at L1386 is refused naming
  the sentence twice (L929 and L1368). Build the case from those two outputs: after the second print there is ONE hole with
  that key, and a `NOT CHECKED:` line naming it accounts for it.
- Constructed, must hold: the hole printed a third time after it was accounted -> still accounted, no refusal for it;
  a DIFFERENT not-checked sentence in the re-read -> a new hole (it still flags); the same count printed twice by two runs
  of a check -> unchanged from today (state what today does and pin it); a named record read cut twice (round 6.2) ->
  unchanged, one hole.
- Constructed: a `python -I ".../plan_review_guard.py" review <file>` call whose output holds a reviewer sentence "I did not
  read X, so whether Y exists is not checked." followed by the SETTLED line quoting 'not checked' -> ONE hole (the
  reviewer's sentence), none for the SETTLED line; the same command run again on a changed file with the same reviewer
  sentence -> still one hole.
- Rounds 1-6.2's existing cases unchanged and passing; list any whose verdict changes, with why.

## How
Worktree `C:\VIsual Studio Projects\Operations-kor-whole-narrow-7`, branch `kor-whole-narrow-7`, at origin/develop 6b8ce89f.
- CASES FIRST, committed alone (`kor whole round 7 A: cases (codex)`) in a new `WholeGateRound7Tests.cs`, every case that
  asserts the new behaviour failing on 6b8ce89f; then the change (`kor whole round 7 B: <one line> (codex)`) with the
  rule comment updated (CHECKS / ALLOWS / DOES NOT CATCH). Never amend A after B starts.
- Proof: the gate's tests only (`dotnet test --filter "FullyQualifiedName~WholeGate"`, `set -o pipefail` if piped) - X of Y.
  Do NOT run the full suite: the coordinator runs it once and compares with `kor testdiff`.
- Replay, old (6b8ce89f) -> new, with `kor whole --replay` on a copy of the first 1,390 lines of the b29f5df2 transcript:
  flags/holes, door moments, refusals, each changed line listed.
- Rule 11: what the cases compare, what they do not, and one same-class fault still missed (for example: the same
  statement reworded by a second reviewer, or a clipped key that no longer equals its first copy).
- READ BOUND: WholeGate.cs, WholeTranscript.cs, the Cli's whole verb, the WholeGate test files, and transcript b29f5df2 only
  (lines 920-935 and 1360-1390 plus their tool calls and results; the rest only through the replay verb). No other
  transcript, refusal row, share or database. The coordinator holds back moments from another session for its check.
- Keep TEMP/TMP normal. Commit locally with `git -c core.hooksPath=<an empty folder> commit ...`; the coordinator reviews
  every commit and pushes. Must not: push, install kor, edit outside this worktree, change any other guard, settings or
  hook, write the live database, touch another machine.

## Response
`docs/codex/CODEX-KOR-WHOLE-NARROW-7-RESPONSE.md`, committed last: per change the cases (red on 6b8ce89f / green after) and
the change (file:line); the gate-test count X of Y; the replay table old -> new; rule 11; your start and end times read off
the clock; then anything wrong in this brief.

# CODEX kor whole, round 7 part 2: the plan-review guard's settle line, as it is really printed

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework coordinator framework-15, 29 Nov 2026) - the kind of session this gate checks
(#133998). Check every statement against the code.

## Size
ONE tiny job on top of your round 7 (HEAD f77ede61): one pattern in `Kor.Operations.Framework/Whole/WholeGate.cs`, about 5
cases, one short response. Expected run: about 8 minutes. Nothing else changes; if it grows, STOP and say so.

## Why - the round 7 brief gave you the wrong text, and that was the coordinator's fault
Round 7 change 1 (one statement, one hole) is checked and sound: the second copies are gone on the Operations case and on a
held-back session, seven whole sessions show no other change, and the gate tests are 291 of 291 on a Release build.
Change 2 did not land on real output. The round 7 brief quoted the guard's settle line with its ending cut to "...". The
real text, from Framework `tools/plan_review_guard.py:487-488`, is exactly two lines (with `{why}` filled in by the guard,
for example `not checked` or `Not checked` or `timed out`):

    SETTLED BY THE GUARD: the answer says '{why}' about its own search, so absence of existing work is unproven.
    VERDICT: CHANGE - finish the search for existing commands/tools/gates of this kind, then review again

Your pattern (WholeGate.cs:688) removes the quoted `'{why}'`, which works - but the line ENDS in "unproven", and UNPROVEN
is itself in `HolePhrase` (:200). So on the installed-vs-built replay of the held-back session the line is still a hole,
now keyed `answer says about its own search, so absence of existing work is unproven.` Your round 7 fixtures end the line
with other words ("so this is its declared scope"), so the tests never met the real ending.

## The change
In the output of a review call (`IsReview`), the guard's settle line as printed above - the whole line, from `SETTLED BY THE
GUARD:` to its end - yields NO hole: it is the guard explaining its own verdict, not a statement by the reviewer or by this
session about something left unchecked. Match the line as the guard writes it; do not remove "unproven" from `HolePhrase`
and do not exempt any other line. Also (review 4034): the quoted `{why}` may itself hold an apostrophe - the line must
still be recognised.
What stays exactly as round 7 left it: the reviewer's OWN sentence above the settle line (for example "I did not read the
table, so whether a session column exists is not checked.") is still one hole, to be accounted once.

## Cases (first, red on f77ede61)
- The two real lines above, verbatim, after a reviewer sentence that holds "not checked", in the output of
  `python -I ".../plan_review_guard.py" review <file>`: ONE hole (the reviewer's sentence), none for the settle line; with
  `{why}` = `not checked`, `Not checked`, `timed out`, and one value holding an apostrophe.
- The same two lines when the reviewer's text has NO hole sentence of its own: no hole at all.
- Control, must still flag: a line "absence of existing work is unproven." that does NOT begin with `SETTLED BY THE GUARD:`
  in the same output -> a hole; the settle line printed by a command that is not a review call -> unchanged from today
  (say what today does and pin it).
- Replace the invented endings in your round 7 fixtures with the real text; say which cases changed and that their verdicts
  did not.

## How
Same worktree `C:\VIsual Studio Projects\Operations-kor-whole-narrow-7`, branch `kor-whole-narrow-7`, on top of f77ede61
(this brief is one commit above it). CASES FIRST, committed alone (`kor whole round 7.2 A: cases (codex)`); then the change
(`kor whole round 7.2 B: <one line> (codex)`) with the rule comment's wording corrected. Proof: the gate's tests only
(`dotnet test --filter "FullyQualifiedName~WholeGate"`) - X of Y; no full suite. READ BOUND: WholeGate.cs, the WholeGate
test files, and lines 480-490 of Framework `tools/plan_review_guard.py` (read-only; it is in another repo - do not edit
it). No transcript, share or database. Commit locally with `git -c core.hooksPath=<an empty folder> commit ...`. Must not:
push, install kor, edit outside this worktree, change any other guard, settings or hook.

## Response
`docs/codex/CODEX-KOR-WHOLE-NARROW-7-2-RESPONSE.md`, committed last: the cases (red on f77ede61 / green after), the change
(file:line), the gate-test count X of Y, your start and end times read off the clock, anything wrong in this brief.

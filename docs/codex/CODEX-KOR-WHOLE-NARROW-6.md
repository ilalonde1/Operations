# CODEX kor whole, round 6: two one-line faults that blocked three sessions on 28 Nov

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework coordinator framework-15, 28 Nov 2026) - the kind of session this gate checks
(#133998). Treat every statement as a claim; check each against the code, the transcript named below and the database.

## Size
ONE small job: two regular expressions in `Kor.Operations.Framework/Whole/WholeGate.cs`, about 12 new cases, one response
file. Expected run: about 20 minutes (rounds 1-5 took 26 to 37 minutes from brief to last commit with 33 to 60 cases each).
If it grows past these two faults, STOP and say so in the response instead of building more (Ian 28 Nov: one small job at
a time, no overbuilds).

## Why
Ian kept this gate (21 Nov: "It's supposed to make sure you look at the WHOLE of something ingested"). On 28 Nov it refused
board closes in three sessions (d6f5fd54, 6a4ffeb7, 5151ee2a) on text no check had printed. The author's helper read
WholeGate.cs (1,457 of 1,457 lines) and 14 refusals judged wrong; it traced 8 of the 14 to fault 1.
Searched before writing (28 Nov): `rg -il 'kor whole|WholeGate|whole gate'` over the 2,245 files of Operations docs/ - 15
hits, the ten round 1-5 files among them; neither fault below is in any of rounds 1-5 (round 3's RecordReader item is the
`.jsonl` case comparison), and 0 of the 4 WholeGate test files mention `kor_brain` or `sys.path.insert`.

## Fault 1 - a record read with a QUOTED script path is taken for a check run (false refusal, self-feeding)
`RecordReader` (WholeGate.cs:354) has `kor_brain\.py\s+(?:show|render)`. Sessions run it as
`python -I "C:/VIsual Studio Projects/Framework/tools/kor_brain.py" show --lane "Operations" --name <record> 2>&1 | head -80`
- the closing quote sits between `.py` and the space, so the reader is not recognised (the `kor.exe` alternative in the same
pattern already allows `""?`). The record's stored prose is then read as this session's check output: a quoted "16 of 16 ...
wrong" became 16 flagged items, and a record whose text says OUT OF SCOPE became a hole. Opening the record again runs the
same unrecognised reader, so each look adds a new flag and the refusal can never be cleared (finding #141064).
- Given case: session d6f5fd54, transcript `C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Operations\
  d6f5fd54-d1f4-4657-9df3-6a10a66f615a.jsonl`, the Bash call at L1109 (command above), GuardRefusal 11744-11747 (Framework
  board row 2418, fault 2). The helper's replay of the first 1,112 lines on the installed kor: REFUSE at L1109 Reply W1;
  the first 1,108 lines: 0 refused. (Find the folder by the session id if the path differs.)
- Required: a record reader is recognised whether its script path is bare, double-quoted or single-quoted, for every
  script and verb the pattern names (check each alternative for the same gap, not only kor_brain.py); and the same reader
  with its output sent to a file that the session then reads is still stored text, not a run.

## Fault 2 - a read-only SELECT on the board is taken for a board write (false refusal)
`DoorOf` (WholeGate.cs:1006): a board write is `oversight.Commitment` plus the word UPDATE or INSERT anywhere in the command.
`python -I -X utf8 -c "import sys; sys.path.insert(0, r'...tools'); import kor_review; rows=kor_review.rows('SELECT Id,
State FROM KorStandards.oversight.Commitment WHERE Id IN (...)')"` is a read; `sys.path.insert(` supplies the word and the
call becomes a Board door (refused W1 "not accounted for in this board write"). With `State = 'done'` in a WHERE clause the
same read would also become a close (:1007).
- Given case: construct it from the command above (the real moment is held back).
- Required: a command or .sql text whose only SQL statement on oversight.Commitment is a SELECT is not a Board door and not
  a close. UPDATE and INSERT statements against oversight.Commitment stay Board doors exactly as now - inline, in a
  heredoc, and in an `oq.py -i` file - and a close stays a close. If you cannot tell, it is a write. The ONLY verdict
  that may change is a pure read: every text that is a Board door today and holds any statement other than SELECT against
  oversight.Commitment (a MERGE with WHEN MATCHED THEN UPDATE included) stays a Board door. Text with neither word
  (a bare DELETE) is not a door today (:1006): leave that as it is and name it in the response's rule-11 list as a miss.

## Must still refuse (judged right - do not lose them)
GuardRefusal 11740 (d6f5fd54 L261, W1 at Reply: disagreements described from a top-15 print) - in your transcript, replay it.
Rounds 1-5's MUST REFUSE cases stay red-to-refuse; no existing case changes verdict except where one of the two faults is
the reason, and each such case is listed in the response with why.

## NOT in this job (known, judged, for later rounds - do not touch)
Number misparses (`formulas=N errors=0`, `uniq -c` columns, `REFUSED: 21`, an echoed `3 of 369 match`); a script that prints
stored GuardRefusal text through a variable table name; a board close made by a .py script that calls lane_row.py (a false
allow); prose in a reviewer's or another tool's output. Name any you had to brush against; fix none.

## How
Worktree `C:\VIsual Studio Projects\Operations-kor-whole-narrow-6`, branch `kor-whole-narrow-6`, at origin/develop 73be387e.
- CASES FIRST, committed alone (`kor whole round 6 A: cases (codex)`) in a new `WholeGateRound6Tests.cs` beside
  WholeGateRound5Tests.cs, each new case failing on 73be387e; then the change (`kor whole round 6 B: <one line> (codex)`)
  with WholeGate.cs's rule comment updated (CHECKS / ALLOWS / DOES NOT CATCH). Never amend A after B starts.
- Proof: the gate's tests only (`dotnet test --filter "FullyQualifiedName~WholeGate"`, with `set -o pipefail` if piped) -
  state X of Y. Do NOT run the full suite: the coordinator runs it once and compares with `kor testdiff`.
- Replay: `kor whole --replay` on transcript d6f5fd54 (truncated copies in a scratch folder are fine), old -> new, with the
  count of refusals before and after and each changed line listed.
- Rule 11: for each fault, the properties the cases compare, the ones they do not, and one same-class fault still missed.
- READ BOUND: WholeGate.cs, WholeTranscript.cs, Program.Whole.cs, the four WholeGate test files, transcript d6f5fd54 only
  (the lines the refusals cite plus their tool calls/results), SELECTs on oversight.GuardRefusal for Id 11740 and
  11744-11747 only through `tools/SqlQuery/oq.py`. No other transcript, refusal row, share or database. The author holds
  back live moments of both faults and two judged-right refusals for the check.
- Keep TEMP/TMP normal. Commit locally with `git -c core.hooksPath=<an empty folder> commit ...` (the shared post-commit hook
  writes the database); the coordinator reviews every commit (kor_review) and pushes through the pre-push gate. Must not:
  push, install kor, edit outside this worktree, change any other guard/settings/hook, write the live database, touch
  another machine.

## Response
`docs/codex/CODEX-KOR-WHOLE-NARROW-6-RESPONSE.md`, committed last: per fault the cases (red on 73be387e / green after), the
change (file:line), the gate-test count X of Y, the replay table old -> new, rule 11, your start and end times read off the
clock, then anything wrong in this brief.

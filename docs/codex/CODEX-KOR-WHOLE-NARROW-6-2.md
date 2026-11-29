# CODEX kor whole, round 6 part 2: a record read CUT is a partial look - keep that catch, for the right reason

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework coordinator framework-15, 28 Nov 2026) - the kind of session this gate checks
(#133998). Treat every statement as a claim; check each against the code, the transcript named below and the database.

## Size
ONE small job on top of your round 6 (HEAD 96001164): one rule in `Kor.Operations.Framework/Whole/WholeGate.cs`, about 8
cases, one response file. Expected run: about 15 minutes (round 6 took 12 by your own clock). If it grows past this one
rule, STOP and say so in the response (Ian 28 Nov: one small job at a time, no overbuilds).

## Why
Round 6 is right and checked: held-back wrong refusals gone (6a4ffeb7 L429/L615, 0f673f6a L169, 5151ee2a L4467), judged-
right 11740, 11719 and 11823 kept, gate tests 271 of 271 on the coordinator's Release build. But the coordinator's check
found that round 6 fault 1 also removes the four refusals this gate is judged most right about: GuardRefusal 11713, 11714,
11715, 11717 (session a4053fa7, W3 at Board, all four judged right). At L890 that session ran
`python -I "C:/VIsual Studio Projects/Framework/tools/kor_brain.py" show --lane Operations --name reference_weekly_deadlines_
email_deltekdeadlinesync_2026_09_17 2>&1 | cut -c1-500 | head -25` - a memory record read CUT - then closed board rows on
it without ever reading the record whole (Ian, #140393: "THE most destructive thing you do is cursory looks at whole
documents or records and then make decisions based on those partial looks"). The gate refused the close only because the
record's prose happened to contain the words OUT OF SCOPE and the quoted path hid the reader. With round 6 the reader is
recognised, the prose is stored text, and the close passes: coordinator replay of the first 990 lines, flags/holes in the
ledger 1 on installed kor 1.0.0+73be387e, 0 on your build. A lucky catch is gone; the partial look is still a partial look.
Searched before writing (28 Nov): `rg -il 'IsCut|read cut|cut read'` over the 2,247 files of Operations docs/ - 2 hits
(round 1's response, and an unrelated engineering brief); 0 of the WholeGate test files have a case with a record reader
piped to head, tail or cut.

## The one rule
A recognised reader of ONE stored record (today: `kor_brain.py show|render --name <record>`; add a `kor` verb only if it
prints one named record's body - check, do not assume) whose output is CUT (`IsCut`, WholeGate.cs:894, with its existing
KeptWhole exemption: a head/tail limit that provably kept every line is not a cut) puts ONE hole in the ledger, keyed on
the record: `record <name> read cut (<the cut>)`.
- It is discharged by a later UNCUT read of the same record through a recognised reader, or accounted the way holes are
  today (`NOT OPENED: ...` / `NOT CHECKED: ...`, :1220-1228). It behaves at the doors exactly as an existing hole does
  (W1 at Reply/SendMessage/Board, W3 at a close or step).
- It can NEVER feed itself: an uncut read of the record adds no flag; a second cut read of the same record while the hole
  is open adds no second hole; the record's own prose (counts, OUT OF SCOPE, not checked) stays stored text and adds
  nothing, cut or uncut. This is the round 6 fault 1 guarantee and it must hold.
- A reader of many records or of a listing (`kor recall`, `kor start`, `kor events`, `guard_log.py`, `board_render.py`,
  a SELECT) cut by head/tail is NOT in this rule - leave those exactly as round 6 left them.

## Cases (first, red on 96001164)
1. Given, real: session a4053fa7, transcript `C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Operations\
   a4053fa7-2d77-4fe3-bb04-c97a14ad036c.jsonl`: the Bash call at L890 (above), then the board close - a Write of
   `board-pmtools-done.sql` at L960 (`UPDATE oversight.Commitment SET State = N'done' ...`) run by
   `python -I tools\SqlQuery\oq.py -i "<that file>"` at L964, again at L974 and L981. The .sql file is gone from disk, so a
   plain `--replay` does not see the door today (0 refused on both builds): build the case in memory from the transcript's
   own Write content. Required: the close REFUSES (W3) naming the record read cut; after an uncut `kor_brain.py show` of the
   same record it passes.
2. Constructed: the same cut read then a Reply - W1 until accounted or read uncut; both quote styles and a bare path.
3. Constructed, must PASS: an uncut read (no flag); `| head -80` where fewer than 80 lines were printed (KeptWhole); a cut
   read followed by an uncut read then a close; two cut reads of one record then one uncut read (one hole, discharged).
4. Constructed, must PASS: round 6's four `QuotedRecordReadersKeepStoredProvenance` cases unchanged in meaning - where one
   of them is a cut read with no later uncut read, say so in the response and state its new verdict and why; no other
   existing case changes verdict.

## How
Same worktree `C:\VIsual Studio Projects\Operations-kor-whole-narrow-6`, branch `kor-whole-narrow-6`, on top of 96001164.
- CASES FIRST, committed alone (`kor whole round 6.2 A: cases (codex)`), added to `WholeGateRound6Tests.cs` or a new
  `WholeGateRound6CutTests.cs`, each new case failing on 96001164; then the change (`kor whole round 6.2 B: <one line>
  (codex)`) with the rule comment updated (CHECKS / ALLOWS / DOES NOT CATCH). Never amend A after B starts.
- Proof: the gate's tests only (`dotnet test --filter "FullyQualifiedName~WholeGate"`, `set -o pipefail` if piped) - X of Y.
  Do NOT run the full suite: the coordinator runs it once and compares with `kor testdiff`.
- Replay, old (96001164) -> new, on prefixes of d6f5fd54 (261, 1108, 1112) and a4053fa7 (892, 990): flags/holes, door
  moments, refusals, each changed line listed. d6f5fd54 L1109 is `... | head -80`: report what it does now and why.
- Rule 11: the properties the cases compare, the ones they do not, and one same-class fault still missed (for example a
  record read cut by a tool other than head/tail/cut, or a file of records read partially with Read).
- READ BOUND: WholeGate.cs, WholeTranscript.cs, the Cli's whole verb, the WholeGate test files, transcripts d6f5fd54 and
  a4053fa7 only (the lines named above plus their tool calls/results), SELECTs on oversight.GuardRefusal for Id 11713,
  11714, 11715, 11717, 11740 and 11744-11747 only through `tools/SqlQuery/oq.py`. No other transcript, refusal row, share
  or database. The author holds back live moments in other sessions and cases written at the check.
- Keep TEMP/TMP normal. Commit locally with `git -c core.hooksPath=<an empty folder> commit ...`; the coordinator reviews
  every commit (kor_review) and pushes through the pre-push gate. Must not: push, install kor, edit outside this worktree,
  change any other guard/settings/hook, write the live database, touch another machine. Delete nothing of round 6.

## Response
`docs/codex/CODEX-KOR-WHOLE-NARROW-6-2-RESPONSE.md`, committed last: the cases (red on 96001164 / green after), the change
(file:line), the gate-test count X of Y, the replay table old -> new, rule 11, your start and end times read off the clock,
then anything wrong in this brief.

# CODEX-PLAN-STEPS-AT-START - the session start lists a plan's steps that have no board row (board row 2072, small half)

Worktree: `C:\VIsual Studio Projects\Operations-plan-steps`, branch `plan-steps` at Operations develop 4dd413dd.
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database (SELECT only). Expected size: one option, one small reader, one tail line on the board part, one
test file. About 30 minutes. Do NOT run the full test suite (the coordinator runs it alone).

## Why (board row 2072; Ian 11 Nov: "But that WAS ALWAYS the plan. Why are important things being reduced or outright omitted?!?!?"; his cut 30 Nov, decision record #144655)
Lanes work only from board rows, so a step of a plan that never got a row vanishes: step 5 of the reset plan (the
sheet self-check) had no row for a day and nobody saw it. Ian's cut of 30 Nov: build ONLY the small half - at session
start, LIST the numbered steps of a plan he has named that have no board row. It refuses nothing. It gates no close.
It does not look at decision records or compare a row's done-when to his words.

## What exists - change it in place, build nothing parallel
- Searched 30 Nov: no code in `Kor.Operations.Framework` or `.Cli` reads a plan's steps ("PlanStep", "RESET-PLAN",
  "IAN'S PLAN": 0 hits in `.cs`); no table, record kind or file convention marks a file as a plan.
- The board part: `Kor.Operations.Framework/Start/BoardState.cs` (316 lines) reads `oversight.vw_Board`, plus two side
  reads (owed mistakes, guards: 104-127) each rendered as a tail line - `GuardsLine` (308-315) is the pattern,
  including how it says so when its read failed. `BoardRender.Render` adds the tail lines (195-205); the COMPACT form
  (256-271) must keep them.
- A file read at HEAD without touching the working tree: `Start/HandoverState.cs`, `Read` (36-55), with its git
  timeouts. How a section is named on a command line: `kor start-docs --doc "docs/HANDOVER.md#STATE NOW"`
  (`Start/StartDocs.cs`).
- The CLI: `Kor.Operations.Framework.Cli/Program.Start.cs` (`--part board`, `--owner`, `--tag` at 166-171).

## The change
1. A repeatable option on `kor start --part board` and `--part all` (which runs the board too):
   `--plan "<path in the repo>#<heading words>"`. On any other part it is refused with a plain message. It is also
   refused on a tag-only board (`--tag` with no `--owner`): `BoardState.LoadTagged` keeps that board behind a
   confidentiality wall and a plan's step titles are not filtered by tag. Without `--plan` every byte of the board
   part is as today.
2. For each `--plan`: read the file at HEAD of the start folder's repo (as `HandoverState.Read` does). The section is
   the `## ` heading whose text STARTS WITH the given words, through the line before the next `## ` heading.
3. A step is a line in that section that begins, after at most 3 spaces, with a number, an optional lower-case
   letter, a full stop and a space (`5. `, `4a. `). Its text runs to the line before the next step or the section's
   end. Its title is its first `**bold**` run if it has one, else its first 60 characters.
4. A step NAMES A ROW when its text holds the WHOLE WORD `row` or `rows`, in any letter case, followed by a number
   (`arrow 5` and `narrow 12` name no row - one case for each in commit A), and any further numbers joined to it
   by `, ` or ` and ` (`row 2007`; `rows 1997, 1998`; `Rows 2240, 1933`). A step HAS a row when at least one number it
   names is an Id in `oversight.Commitment`, in any state, for any owner (ONE query for all the numbers of all plans).
5. Listed = a step that has no row, unless its FIRST line holds the whole word `DONE` (a finished step needs none).
6. One tail line per plan on the board part, after the guards line, only when something is listed:
   `PLAN STEPS WITH NO BOARD ROW - <path> "<heading>": <n> "<title>", <n> "<title>" (<k> of <N> steps). A step with no
   row is worked by nobody: add its row to the board, or name the row in the step.`
   Over 700 characters: keep the step numbers, drop titles from the end, and say how many titles were dropped.
7. Never silence, never a guess (office rule: an absence claim says what was read): file missing at HEAD, heading
   not found, git timed out, or the row query failed -> ONE line `!! PLAN NOT READ: <path>#<heading> (<why>)` in the
   same place. A section with no numbered step says so the same way. The board part can also be shown from its
   cache when the live read is late (`StartPart.Run`; the cache name is `BoardRender.CachePart`, keyed on the tag
   only): make the `--plan` options part of that cache name, so a cached board never carries another wiring's plan
   line or none - one case; if that cannot be done in place, say so and list it under "does not cover".
8. Nothing is refused anywhere. No enroll-check change. No new table.
9. From the plan review of this brief (30 Nov), each with a case in commit A:
   - `Render` (195-203) builds the tail only when `s.OwedApplies` is true, so an owner other than Framework has no
     owed block and no guards line: there the plan line is the tail on its own. One case for a non-Framework owner.
   - `--part all` runs the board too (`Program.Start.cs` 37, 163): `--plan` is accepted with `all` and the line is
     on the board there. One case.
   - `DONE` is upper-case only, a whole word: `done`, `undone` and `done-when` on a first line do not hide a step.
     One case.
   - The tail's length comes out of the rows' budget (`Rows`, 212). Keep the `!! PLAN NOT READ` line short, and
     report the board part's character count for Framework's real board before and after, and whether the plan line
     pushed it into COMPACT.
   - Nothing reaches a session start until a `--plan` is added to a repo's board hook line, which you must not edit:
     hand back the exact hook command line for Framework with
     `--plan "docs/RESET-PLAN.md#Steps, in order" --plan "docs/HANDOVER.md#IAN'S PLAN"`.

## Cases first (commit A), then the change (commit B), then the response (commit C)
Commit A alone, red at 4dd413dd (say how many are red), pure where it can be, made-up plan text, ids and names only:
- a section of 6 steps: one naming an existing row, one naming two rows of which one exists, one naming a row that
  does not exist, one naming none, one naming none but DONE on its first line, one `4a.` step naming none -> the line
  lists exactly the third, fourth and sixth, with their titles and `3 of 6 steps`;
- the row number on a step's THIRD line counts; a number after the word `review` or a `#123456` record id is NOT a
  row; `rows 10, 11 and 12` reads three numbers;
- two `## ` sections with steps numbered alike: only the named section is read; a heading given by its first words;
- an indented list (one space before `1.`) is read; a line `2026. ` inside prose in the middle of a step - say in the
  response what your rule does with it and why;
- each failure of 7 -> its `!! PLAN NOT READ` line with the why, and the rest of the board part unchanged;
- a line over 700 characters -> numbers kept, titles dropped from the end, the count of dropped titles stated;
- the COMPACT board form keeps the line; two `--plan` options give two lines in the order given;
- DIFFERENTIAL (office rule 11): with no `--plan`, the board part equals, byte for byte, the text the code at
  4dd413dd gives for the same rows - pin it in commit A before the renderer is touched;
- `--plan` with `--part record`, `state`, `memory`, `records`, `pages` -> refused, nothing on stdout;
- one throwaway-repo case (as `StartTests.cs` 392-409 builds one): the plan committed, then edited in the working
  tree without a commit -> the committed text is what is read.
No existing test should need changing; if one does, list it in the response with the reason.

## Proof and hand-back
- Run ONLY the `Start*` and `Board*` test classes of `Kor.Operations.Framework.Tests` (filter on the class-name
  prefix), at base and after. `set -o pipefail` or do not pipe a dotnet command. Report by name, from YOUR base run,
  every test red at base; do not fix or loosen one.
- Time: the median of 20 runs, before and after, of `start --module Framework --part board --owner Framework --text`
  from the worktree's own build with a temp `--cache-dir`, and after only, the same with one `--plan`. If one plan
  adds more than 0.15 s to the median, say so plainly and stop there.
- Hand back `docs/codex/CODEX-PLAN-STEPS-AT-START-RESPONSE.md`: commits A/B/C; each case red-then-green; test counts;
  the query you added; the timing; and, in its own section, what this covers, what it does not, and one same-class
  fault it would still miss (office rule 11). Start from: a step that names a row which delivers something else has
  a row; a step written without a number is not a step; a plan in a file nobody wired is never read; a row named
  only by a bare number in brackets (`(1308, 1309)`) is not seen as a row; a step whose row was closed as dropped
  still has a row.

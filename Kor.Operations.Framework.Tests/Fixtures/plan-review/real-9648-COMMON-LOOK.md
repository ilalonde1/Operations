# 30816-02 M Residences - THE COMPLETE LOOK - common brief for every look helper (lead 980f318b, 3 Dec 2026)

Ian 3 Dec 15:4x (record #150916): "look at EVERYTHING up front COMPLETELY. Then LOOK AGAIN. Then build the outputs." His
standing orders: #133888 the whole source ledger up front, every item X of Y, never a sample; #132080 all faults found cheaply
up front; #132943 render and look. This is the LOOK. NOTHING is fixed, built, committed or run against a model writer.

## ABSOLUTE RULES
- NO scripts of any kind: no .py, no .ps1, no python -c, no heredoc programs, anywhere (a guard refuses them). Use ONLY:
  `takeoff` verbs (C:\VIsual Studio Projects\KOR.Drafter\Kor.Operations.EngineeringTools.TakeoffCli\bin\Debug\net8.0\takeoff.exe),
  the Read tool to LOOK at pictures (keep each picture you Read under 50 KB: render at a size that keeps it under, or several
  crops), Grep/Glob, and plain shell (ls, grep, sort, uniq, wc) to count. Do not build, test, edit or commit in any repo.
- Read C:\VIsual Studio Projects\Operations\CLAUDE.md rules 1, 2, 5, 9, 12 first. X of Y always, with Y counted. A thing you
  did not look at is NOT CHECKED, never assumed.
- Every storey of your group is looked at ON ITS OWN, even where one sheet serves several storeys (a typical sheet): render
  v2's model for each storey separately and compare it to the sheet.

## INPUTS (read-only)
- v2 model (what was delivered last night, under review): `C:\VIsual Studio Projects\KOR.Drafter\work\30816-02-m-residences\v2\30816-02 M Residences - ETABS whole building P3-L42 - 2026-12-03 v2.e2k`
- KOR's structural PDF (30 Nov 2026, current): `...\work\30816-02-m-residences\inputs\30816-02 2026-11-30 M Res Stickfile.pdf`;
  page/sheet/level index `...\inputs\stick-index.csv` (page 34 = S2.23 Tower Level 37, etc.).
- KOR's CAD, converted today with only KOR's element xrefs bound: `...\inputs\cad\dxf-v3\30816-Level <name>.dxf`
  (P3A, P3, P2, P1, 1, 1 Upper, 2, 3-36, 37..42). NOTE: X-GRIDS-TOWER did not bind (no tower grid lines); X-COLS-L1 & MEZZ did
  not bind (L1 / L1 Upper sheets have no columns from CAD); the "Level 3-36" DXF also holds detail views beside the plan.
- Architect's set (elevations and uses only): `...\inputs\M Residences - prior to full IFC check set (28 Jan 2026).pdf`,
  index `...\inputs\arch-index.csv`.
- Ledgers from last night (facts read from the drawings, as hints - confirm on the drawing): 
  `...\work\30816-02-m-residences\session-728c1e67-scratchpad\jim-2dec\ledger\` (A = KOR non-plan sheets incl.
  column-schedule.csv, shear-wall-schedule.csv; B1 typical plans; C* architect; B2v podium corrections).
- What is already known to be wrong (fold in, do not re-discover blindly): Codex audit + verification
  `C:\VIsual Studio Projects\KOR.Drafter\docs\codex\CODEX-30816-02-PACKAGE-AUDIT-RESPONSE.md`;
  `...\work\30816-02-m-residences\cad-check\FIX-LIST-1.md`; `...\v3-cad\compare-all.txt` (CAD vs v2 counts, coarse);
  `takeoff e2k-base-support` on v2: 45 ON NOTHING, 17 PARTLY.

## CONVENTION
Members drawn on a plan sheet are written to the storey ABOVE that sheet's level in v2 (the composer's MembersRiseToStoreyAbove):
the walls on the L37 sheet are v2 storey L38's members. The slab of a sheet sits at the sheet's level. Say which you compare.

## TOOLS (existing)
- `takeoff render "<pdf>" "<outDir>" <dpi> <firstPage> <lastPage>` - PDF page to PNG.
- `takeoff model-render "<v2.e2k>" "<out.png>" "<title>" --storey <S>` - one storey of the model.
- `takeoff dxf-render "<plan.dxf>" "<out.png>" --size <px>` - the CAD plan.
- `takeoff e2k-compare <reference.e2k> <candidate.e2k> <storey>` - coarse counts only (CAD model: ...\v3-cad\cad.e2k).
- `takeoff model-audit`, `takeoff e2k-base-support` (H7 only).
Pictures go to `...\work\30816-02-m-residences\look\img\<group>\`.

## WHAT YOU WRITE: `...\work\30816-02-m-residences\look\LOOK-<group>.md`
Per storey, a table of EVERY item the sources show for it (walls by mark/grid, columns by mark, slab edge segments and steps,
openings/shafts, slab thickness zones/tags, link beams/headers, transfer beams, crown/parapets, footings where relevant):
| item | grid location | source says (sheet, CAD layer, schedule) | v2 has | status: AS DRAWN / DIFFERENT (how) / ABSENT / EXTRA |
then the storey line: walls X of Y as drawn, columns X of Y, slab edges X of Y, openings X of Y, thickness X of Y, beams X of Y;
the pictures you looked at (paths) and what you saw in one line each; NOT CHECKED items with why; where CAD and PDF disagree,
both, and which is newer. End with your group's totals and every reader gap you met with what it costs.
DONE = every storey of the group done this way. Report at DONE only, under 25 lines: the totals per storey and the file path.

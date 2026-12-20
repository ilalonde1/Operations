# CODEX - Standard Details: audit of the 18 Dec fixes before release

WARNING, read first: this brief was written by a Claude session (the Framework lead, session faaa26e2), a potentially distrusted source (Ian, 18 Nov, #133998). Verify every fact it states against the code before you rely on it; where the brief and the code disagree, the code wins and you say so.

READ-ONLY. Write nothing but your response file. Run no builds that need the network, no Revit, nothing on any other PC, share or database. Ian runs you; report to him.

## What changed since your last audit
Your 18 Dec audit (docs/codex/CODEX-SD-WHOLE-AUDIT-2026-12-18-RESPONSE.md, pins Operations bf2339da, KOR.Drafter 01616440, KOR.RevitTools 62f729e) found 36 findings. 33 were confirmed and fixed today, plus 3 builds and some rulings, in these ranges:
- Operations: bf2339da..d628b5a9 (origin/develop), Kor.Operations.App/StandardDetails and its tests.
- KOR.Drafter: 01616440..489439f5 (fs01 standard-details-rendered-image-store): src/KOR.Drafter.Bridge, src/KOR.Drafter.Pipeline (Covers), Kor.Operations.EngineeringTools.Core/StandardDetails, db/206, db/208, db/209, db/210 and tests.
- KOR.RevitTools: 62f729e..476b4ca (fs01 main): the KOR Details palette and CAD Detail, and their tests.
HOW TO READ: `git log`, `git diff <from>..<to>`, `git show <sha>:<path>`, `git grep <pattern> <sha>` in each repo's folder under C:\VIsual Studio Projects (Operations, KOR.Drafter, KOR.RevitTools). All six shas are local. Never read the working folders' files; never fetch or pull.
Where each fix went, by finding: C:\VIsual Studio Projects\Framework\lanes\2026-12-18\PROGRESS-SD-FIX-R.md, PROGRESS-SD-FIX-D.md, PROGRESS-SD-FIX-O-A.md, PROGRESS-SD-FIX-O-B.md (claims by the workers - verify).

The workers' progress files say "not merged" for some branches: they were written before the lead merged them (18 Dec
14:3x-17:2x). Check it yourself: in each repo, `git merge-base --is-ancestor <from> <to>` and `git branch -a --contains <to>`,
and confirm O-A's commits 77382665, 11a30bce, da4738e0 are ancestors of d628b5a9; say which branch each pin is on.
Limit task 2 to the named paths (bf2339da..d628b5a9 may hold unrelated develop commits). Some fixes were reworked in review
(e.g. F02 -> 8605760c, F34 -> 0a9fbdd4): judge the final code at the pins, not the shas in the worker notes.

## Your three tasks
1. CLOSED OR NOT: for each of your 33 BLOCKER/MAJOR findings (F01-F29, F33-F36), is it fixed at the new pins? Give the file:line that fixes it, or OPEN / PARTLY with why. Two were deliberately left: F13's manual Update Bluebeam path (needs a db record) and F36's full governed layer table (an interim check of 6 named layer rules was built instead). Say whether each interim is sound.
2. NEW DEFECTS in the changed code only: correctness, data loss, a refusal that never fires, a write without its guard, a test that cannot fail, UI text that says something the code does not do, and anything the fixes broke. Pay most attention to: the approval signature (F33: db/210, ViewSignature, MasterPublisher) - can a publish send every approved detail back to pending; the sheet row version (F23, db/208) - can a correct save be refused; the publish's bridge hash (F04, query fileinfo hash) - can a publish refuse forever; Export to CAD from the MASTER (F08) and its layer check (F36); migrations 206/208/209/210 - safe to apply to a live database with data, and in which order relative to the app. Each finding: severity (BLOCKER / MAJOR / MINOR), file:line, the concrete input that breaks it, the smallest fix.
3. RELEASE ORDER: the planned order is migrations 206, 208, 209, 210 -> bridge 1.0.87 on the Revit PC -> AUTHORING swap + publish -> KOR Tools -> app. Say whether anything in the code makes that order unsafe, and what must be true at each step.

## Output
One file: Operations docs/codex/CODEX-SD-FIX-AUDIT-2026-12-18-RESPONSE.md, three sections matching the tasks, every claim with file:line, then "Not checked". Count everything as X of Y. Under "Not checked" or as a finding: F04's hashing time on the real
111 MB models was never measured - can the bridge's hash query time out and make every publish refuse?

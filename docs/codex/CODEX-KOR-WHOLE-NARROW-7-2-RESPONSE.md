# Kor whole round 7.2 response

Clock readings (UTC): start **2026-11-30 00:10:26**; verification end **2026-11-30 00:12:43**.

Cases committed first as `e96a488b` (`kor whole round 7.2 A: cases (codex)`). Production code was identical to f77ede61: `git diff f77ede61 -- Kor.Operations.Framework/Whole/WholeGate.cs` was empty. The intervening brief commit changed only the brief.

| Cases in WholeGateRound7Tests.cs | Before fix | After fix |
|---|---|---|
| Real settlement after a reviewer hole; reasons `not checked`, `Not checked`, `timed out`, `couldn't check` | Four failures: two holes instead of one | One reviewer hole, accounted once; reprinting preserves accounting; W3 still refuses close |
| Real settlement without a reviewer hole | One failure: unexpected hole | No flags; reply and close allowed |
| Unprefixed `absence of existing work is unproven.` in review output | Pass | Still one hole; W1 refuses reply |
| Real settlement from non-review `python check.py` | Pass | Unchanged: one hole labelled `unproven`; W1 refuses reply |
| Existing plan-guard cases: bare, double-quoted and single-quoted command paths | Three failures after replacing invented endings | Pass with their original flag-count and W1/accounting assertions |

The existing plan-guard cases now use the real two-line settlement in both changed-file fixtures. Their synthetic same-line finding now follows the real settlement on its own line. The three cases' expected verdicts did not change.

Fix committed as `a40e78c5`: `Kor.Operations.Framework/Whole/WholeGate.cs:688` replaces quotation removal with a complete, anchored settlement-line match, allowing apostrophes in the reason and CRLF. The existing `IsReview` boundary remains; `HolePhrase` is unchanged. Rule comments at lines 75 and 685 describe the whole-line exemption.

Both runs used only:

```powershell
dotnet test "Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj" -c Debug --filter "FullyQualifiedName~WholeGate" -nologo
```

Red: **290 of 298 passed**, 8 failed, 0 skipped. Green: **298 of 298 passed**, 0 failed, 0 skipped. `git diff --check` passed.

Checked the brief against WholeGate.cs, the existing WholeGate fixtures, and Framework `tools/plan_review_guard.py:480-490`. Its technical diagnosis and quoted output are correct; historical replay claims were not rechecked within this read bound. Three task files changed. Commits used an empty hooks directory; no push or installation was performed.

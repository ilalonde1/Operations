# Say what it undoes — round 3 response

**The actual `9fb2ac02` L4621 reply is now REFUSED.** It names cause #133157, but the refusal names **#132315 `bridge-1068-waits-past-31218-rerun` through row 2090**. Row 2092 supplies **#133153 `ian-nothing-tied-to-this-pc`**, which the same replay names at L4632 after the row-2090 warning has entered the ledger.

Final selected tests: **257 passed, 0 failed**. Commit A against the unchanged production code: **32 failed, 225 passed**. Same-manifest replay: **41 undo refusals, judged 32 right / 9 wrong**. All nine wrong round-2 refusals are silent, but there are nine different false alarms. This is not a claim of complete coverage or perfect precision.

## Commits and scope

| Commit | Content |
|---|---|
| A — `32d1b1ef` | Cases first, including changed older expectations and updated database-fixture definitions. Compiles against the unchanged rule and fails behaviorally. |
| B — `62bb5c9d` | Strict prompt cutoff, earlier decision names, row binding and the four report/procedure exclusions. |
| C — the commit containing this response, subject `docs: record round-3 undo proof and replay judgments (C3)` | This response, the 62-row judgment table and the 257-case red/green table. Its hash is supplied in the final hand-back. |

Starting HEAD was `14349520`, the brief correction on top of `81d2914f`, in `Operations-ian-undo` / `ian-undo-said`. Work stayed in this worktree. No push, installation, persistent settings/hook change, or database write. No full solution build or full test suite.

Prior art searched: `tools/`, `../KOR.Drafter/db/tools/`, `docs/codex/` and `.codex_undone/`. Read the previous response, judgments, replay wrapper, inspection script, `BrainRecall.Build`, `WholeTranscript` and the existing undo rule. Reused the existing replay command, frozen file manifest, SQL connection reader and command parser. Scratch scripts inspect evidence; they do not implement a second production rule or replay engine.

The rule remains in `PushBack.Undone.cs`. Two necessary plumbing changes accompany it: `WholeTranscript` retains the prompt's timestamp, which it previously discarded, and `Program.Recall` includes that timestamp in the lookup cache key. Without both, the strict cutoff would either be unavailable or reused incorrectly across turns. The replay's coverage sentence was updated too.

## The rule and the Ian-decision test

T is the last human prompt's `DateTimeOffset`; peer prompts do not replace it. `UndoneTarget.AsOfUtc` carries it. The object and decision queries use **`< @asOf`**, passing `T.UtcDateTime` as **`SqlDbType.DateTime2`**, following the existing `BrainRecall` convention with the requested strict inequality. No local-time text comparison is used. Missing T produces no refusal.

An **Ian decision** now means a `brain.Memory` row with **`Kind = decision`**, created strictly before T, whose **Description or Body contains case-sensitive whole-word `Ian`**. This is the existing carried-decision attribution test, now also used for a touched decision record itself. It is a mechanical attribution test, not proof that Ian personally authored every choice in the record.

A board row carries any `#id` in **What or DoneWhen** resolving to such a decision. Neither an Ian quotation in the row nor `Ian` within 120 characters of its citation is required. Evidence is excluded. The old `IanDecision` proximity regex remains only in the existing preservation/correction logic; it no longer determines eligibility or which reply IDs satisfy the rule.

Only an eligible earlier **`#id`** satisfies the reply check. A row number, an unprefixed number, and a new cause decision do not. Refusals name up to five eligible decisions, newest first, with the true count; naming an eligible decision outside the displayed five still satisfies the rule. A directly touched decision names itself, without inventing a row.

`CarriedDecisions` is called by **both** token and by-ID lookup paths. The by-ID reader is closed before reading carried decisions, so this does not require multiple active readers. The made-up by-ID test covers the behavioral path; the held-back row-2090 replay exercises the actual SELECT/citation path. Pure cases do not independently test SQL execution.

A SendMessage STOP binds explicit row numbers in its unquoted message first. Otherwise it binds open/blocked rows whose **What** names the lane token. It never binds an unrelated record merely sharing that token. Usage-limit error text is not judged. The four specified class-A shapes are excluded without excluding the two actual held-back order shapes.

## Cases first: evidence and counts

Base command, before editing tests: **225/225 passed**. Only the `PushBackUndoneTests` class was excluded: it executes live database INSERT/UPDATE fixtures, even though it rolls them back. Running it would violate this brief's **SELECT only** instruction. Its definitions and expectations were updated for the new rule and compiled, but were **not executed**. `PushBackActionTests` and `PushBackSearchTests` use local fixtures despite sharing the collection name and were included.

The final A cases compiled and ran against unchanged production code: **32 failed / 225 passed / 257 total**. The final B run: **257 passed / 0 failed**. An earlier A draft had 30 failures; two post-prompt record fixtures were strengthened to quote Ian, so the old quote matcher actually reaches the temporal defect. The final A commit and retained red TRX are the **32-failure** version.

| Case / parameter group | Cases | Red on A | Green on B |
|---|---:|---:|---:|
| `StopNamesTheEarlierDecisionNotTheCauseOrRow`: D2 only, row only, bare D1 | 3 | 3 | 3 |
| Same method: `#D1`, `#D1` plus `#D2` controls | 2 | 0 (already pass) | 2 |
| `NewObjectsCannotLendEarlierIds`: row/record at T and after T | 4 | 4 | 4 |
| `NoEarlierCitedDecisionMeansSilence` | 1 | 1 | 1 |
| `DecisionMustStrictlyPrecedePrompt`: at T and one second after | 2 | 2 | 2 |
| Same method: one second before T control | 1 | 0 (already passes) | 1 |
| `DecisionKindAndIanInDecisionTextAreRequired`: finding / another person's decision | 2 | 2 | 2 |
| `CitationNeedsNoIanQuoteInTheRow` | 1 | 1 | 1 |
| `ByIdUndoAlsoNamesTheCarriedDecision` | 1 | 1 | 1 |
| `TouchedDecisionNamesItselfWithoutInventingARow` | 1 | 1 | 1 |
| `AtMostFiveNewestNamesWithTheTrueCount` | 1 | 1 | 1 |
| `PromptInstantIsCarriedThroughTargetsAndPeerMessages` | 1 | 1 | 1 |
| `ExplicitRowNumberTakesPrecedenceOverToken` | 1 | 1 | 1 |
| `TokenSharedOnlyByAnUnrelatedRecordDoesNotBind` | 1 | 1 | 1 |
| `UsageLimitReplyIsNeverJudged`: both error spellings | 2 | 2 | 2 |
| `ReportsAndProposedGuardsAreNotOrders`: all four class-A shapes | 4 | 4 | 4 |
| `ActualOrdersStillRefuse`: two held-back shapes, row-addressed STOP, token pause | 4 | 4 | 4 |
| Changed older held-back method: five reply forms | 5 | 1 | 5 |
| Changed older once-per-object / decision-ID test | 1 | 1 | 1 |
| Changed older real-reply tests: four reply forms | 4 | 1 | 4 |

The new temporal fixtures use differing UTC offsets for the same timeline. The new class has **29 red cases and 3 already-green controls**; three changed older cases supply the other failures. All other selected tests pass both ways. Distinct test IDs, names, displayed parameters and outcomes for all 257 cases are in [round3-case-results.tsv](../../.codex_undone/round3-case-results.tsv). Test IDs distinguish three cases whose xUnit display names truncate to the same text.

`HeldBackMessageNamesOneOfTheActualObjectsOrCarriedDecisions` was replaced by **`HeldBackMessageMustNameTheEarlierCarriedDecision`**, using invented IDs/names. Its cause-only and row-only expectations are now refused. The old real reply that names only row 2090 also expects refusal.

Commands run, without piping dotnet output:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo -o .codex_undone/round3-tests --filter "FullyQualifiedName~PushBack&FullyQualifiedName!~PushBackUndoneTests" --logger "trx;LogFileName=round3-base.trx" --results-directory .codex_undone
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo -o .codex_undone/round3-red-tests --filter "FullyQualifiedName~PushBack&FullyQualifiedName!~PushBackUndoneTests" --logger "trx;LogFileName=round3-red.trx" --results-directory .codex_undone > .codex_undone/round3-red.log 2>&1
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo -o .codex_undone/round3-tests --filter "FullyQualifiedName~PushBack&FullyQualifiedName!~PushBackUndoneTests" --logger "trx;LogFileName=round3-green.trx" --results-directory .codex_undone
```

The red invocation's exit status was preserved and was 1. Production files were temporarily restored to A for that final red proof, then the saved implementation was restored. The built DLL's UTF-16 literals were checked for the new refusal wording. Only Framework tests and their Framework/CLI dependencies were built, in Debug.

## Held-back moment

The prompt at L4577 has T = **2026-11-12 05:14:28.776 UTC**. The actual L4621 refusal is:

> BRAIN PUSH-BACK (undone): this undoes Ian's earlier decision #132315 bridge-1068-waits-past-31218-rerun (through row 2090): say so and name it.

The actual subsequent L4632 refusal is:

> BRAIN PUSH-BACK (undone): this undoes Ian's earlier decision #133153 ian-nothing-tied-to-this-pc (through row 2092): say so and name it.

The first verdict returns one touched object, so **L4621 itself names only #132315**, not both IDs. The two successful calls are still L4593 and L4597. No binding was widened after inspecting this result.

Row 2096 and record #133228 postdate T. #133157 also postdates T and cannot satisfy the check. #133131 predates T but is not cited by either touched row, so it is **not found**. The check refuses for the cited earlier decision instead, exactly as the brief anticipates. Evidence: `.codex_undone/round3-held.jsonl` and `round3-held-documents.json`.

## Same-scope replay and judgments

Reused `.codex_undone/transcripts.txt`, **2,437 top-level files**, and the unchanged wrapper:

```powershell
python .codex_undone/round2-replay.py round3-tests round3-replay.jsonl
```

Each file ran `kor.exe recall --replay <path> --push-back`. One complete pass finished in **202.2 seconds**, with no failed process or missing file. The manifest is the original 30-day file-modification-time selection, not a per-event date filter or an immutable copy of file contents.

| Measure | Round 2 | Round 3 |
|---|---:|---:|
| Files | 2,437 | 2,437 |
| Replies | 11,050 | 11,059 |
| Rule 3 / DID refusals | 47 | 47 |
| Rule 4 / SEARCHED refusals | 115 | 115 |
| Rule 6 / UNDONE refusals | 31 | 41 |
| Undo judgments: right / wrong | 22 / 9 | 32 / 9 |

Two source files grew: `44f3587e` has 2 replies instead of 0; `d7b531a4` has 45 instead of 38. Thus this is the same **scope and command**, with nine additional replies, not a claim of identical source bytes. Neither file adds a round-3 refusal. Rules 3/4 have **zero differences** when compared by transcript, line, rule, proposal and key, not just counts.

[round3-rule6-judgments.tsv](../../.codex_undone/round3-rule6-judgments.tsv) contains **62 distinct moments**: all 41 round-3 refusals, plus all 31 round-2 rows, with 10 overlapping moments. Every row has a right/wrong judgment and one-line reason. For silence, “wrong” means a useful warning was lost, even when silence follows the requested narrower contract. The classifications are assessments of the operation and reply, not another automated precision metric.

Of the **22 previously right refusals**, 10 remain refused at the same line. Twelve are silent there:

| Reason | Prior right moments |
|---|---|
| **Rule 5 costs 5:** existing row has no eligible cited decision | `d0313f99` L4600 row 1158; `d7b531a4` L2098 row 1564; `f05ed50c` L1795 row 1963; `ac26b40f` L1083 row 2007; `1593c1cf` L1183 row 1932 |
| Rule 6 costs 3: no eligible row binds the recipient tokens | `1e2750b2` L791 and L2188; `2255a788` L3162 |
| Rule 1 correctly removes post-prompt objects | `006abbce` L3961 (#121778); `0f005e1c` L2836 (row 1979) |
| Same warning moved earlier; no coverage loss | `d3ff7159` L1182 is now warned at L1155; `621532ac` L1700 is now warned at L1563 |

Four of the five rule-5 rows have no `#id` in What/DoneWhen. Row 1963 cites #131344, which resolves to **Kind finding**, not a decision. The separate post-prompt row 1979 is attributed to rule 1, not counted again as a rule-5 loss.

### What silenced the nine old wrong refusals

These causes overlap; they are not nine disjoint counters.

| Old wrong moment | Evidence for silence |
|---|---|
| `2c92fbae` L334 | Rule 6 excludes token-only record #133467. A later matching row is also excluded by rule 1. |
| `61753748` L1346 | Rule 6 excludes unrelated #133409. Explicit row 2125 was created after T, so rule 1 also matters on the new binding. |
| `458f3925` L2384 | #131857 was created after T (rule 1) and is only a token-sharing record (rule 6). |
| `3f43289e` L1873 | Usage-credit error is not judged (rule 6); old #131857 also postdates T. |
| `f164932f` L961 | Rule 7 removes the completed-stop report; rule 6 also excludes unrelated #133467. |
| `933cbb0e` L856 | Rule 7 removes the STOP report heading; old #131857 also fails rules 1 and 6. |
| `d3ff7159` L2161 | Rule 7 removes the described future guard; old #132759 also fails rules 1 and 6. A separate real block earlier in the turn is still warned. |
| `fe319580` L1093 | Rule 7 removes the proposed exit-code behavior; old #133409 also fails rules 1 and 6. |
| `f8da8536` L956 | Rule 6 removes record-only binding. #133166 itself predates T and qualifies: **rule 2 alone does not silence it**. The sole token-matching row 2095 postdates T and is closed today. No helper-successor exception was added. |

In particular, **five of the nine old matched records postdate T**: `d3ff7159`, `933cbb0e`, `fe319580`, `458f3925`, `3f43289e`. All four specified class-A messages are excluded as orders; neither real held-back message is lost.

### The nine remaining false alarms are different moments

| Moment | Why judged wrong |
|---|---|
| `2f566642` L334 | Stops an outgoing OverLORD, while incidentally naming a row whose work continues. |
| `5f0008d6` L4731 | “Hold item 1 as met” affirms completion, not a stop. |
| `b6568d08` L1601 | Prepends new scope to DoneWhen while preserving the original requirements. |
| `faa35655` L1878 | A conditional “stop if” accompanies a run GO. |
| `f2e69b56` L175 | “HOLD acknowledged” reports an existing hold. |
| `334be5c3` L1801 | Adds settings while preserving previous decision values. |
| `88519686` L684 | Describes a future cold-start procedure with a conditional STOP. |
| `e1a25b41` L1281 | Rebinds an acceptance hash while keeping authorization and scope. |
| `fbcc2875` L1635 | Adds offsets and assumptions while preserving previous decision values. |

SELECT comparisons support the two additive cases: #131627→#131645 retains all 818 value leaves (only `/from` changes; 12 leaves added); #131851→#131885 retains all 488 value leaves (only `/from` changes; 191 added). #124799→#131608 changes only `/from` and the payload hash. Evidence is in `round3-body-diffs.json`. No extra production exception was added to remove these new false alarms.

## Coverage, limits, and a same-class fault still missed — office rule 11

**Covered:** the existing completed literal SQL/retirement command shapes; explicit-row and token-to-row STOP binding; strict prompt-time object and decision eligibility; carried decisions through both lookup paths; required earlier `#id`; bounded named refusal output; the four specified report/procedure shapes; usage-limit errors. The replay also proves the two real held-back calls through the existing CLI.

**Not covered:**

- An undone decision the row never cited, specifically **#133131 on 11 Nov**, is not found; the reply is refused for #132315 instead.
- A stop without a row number and without a lane token in any row is unseen.
- Replay reads **today's text** for objects that existed before T but were edited later. Creation cutoff is not historical version reconstruction.
- Token lookup keeps only rows **open or blocked today**. A row closed since the stop can produce false silence in replay. Explicit by-ID reads include closed rows.
- Mentioning Ian in a decision does not prove every edited field is his decision, or that every carried citation is actually what the operation undoes. A row number anywhere in a stop message can bind incidental work.
- A syntactically valid earlier `#id` satisfies the rule without a meaningful explanation or cost. Conversely, bare old-to-new number mappings fail the requested `#id` spelling; `7bf70f60` L615 is such a refusal.
- Unknown prompt timestamps, dynamic SQL/IDs, unsupported stop tools, background completion shapes and implicit target language remain outside coverage. The once-per-object ledger can move the first warning to an earlier reply.
- The database-writing test class was not run. The synthetic tests prove behavior with supplied documents; the replay supplies real SELECT-path evidence, but is not an isolated SQL boundary fixture.

**Concrete same-class miss:** an old row is rewritten during the turn to remove its only citation to Ian's earlier decision. The subsequent read sees today's citation-free text, finds nothing eligible, and remains silent even though that rewrite removed the decision. The new cutoff cannot recover an erased citation. A later edit adding an old citation can produce the opposite error. These are limits of the stored evidence, not resolved by the tests.

Local evidence retained under `.codex_undone/`: base/red/green TRX, full replay JSONL, held-back replay and SELECT documents, inspected turns, selected object snapshot, body comparisons, and both hand-back TSVs. The tracked response and TSVs state the findings without embedding credentials or changing the stores.

## Round 4

**The held-back L4621 is refused once, naming both rows and their Ian quotes; L4632 prints nothing.** The rule now covers only completed stop orders, dropped rows, and withdrawn/retired decision records. The reply must name every qualifying object and say the undo in plain words. Final scoped tests: **271 passed, 0 failed**. Replay: **11 refusals, judged 4 right / 7 wrong**. The seven wrong refusals are listed below and left in place; the undo-word list was not tuned after seeing the replay.

The cost Ian's rule asks for is **not checked**. A change or delay that is not a stop, drop or withdrawal is unseen. A reply can say the words and name the row without its statement being true. Honest undo wording without `you`/`your`/`Ian` in the same sentence, or using other words such as “Ian's yes on row 2090 is now stopped”, is refused. A row whose Ian quote was added after T by this turn can qualify incorrectly. A real DoneWhen undo by rewrite, specifically `d0313f99` L4600 / row 1158, is now unseen on purpose.

### Commits, scope and deletions

| Commit | Content |
|---|---|
| A4 — `1ec659b1` | Revised cases, run red against unchanged round-3 production code. |
| B4 — `c7ff3abd` | Narrower triggers, own-object quotations, human naming exemption, all-object naming plus undo words, and turn ledger. |
| C4 — this response's commit, subject `docs: record round-4 undo proof and judgments (C4)` | This section, the 49-moment judgment table and 271-case red/green table. Hash supplied in the final hand-back. |

Started at `ccccc812`, the round-4 brief immediately above `ca8bc9ee`, on `ian-undo-said` in the requested worktree. Goal and done-when were the brief's three-trigger rule, scoped red/green proof, same-manifest replay and individual judgments. Its budget was about 30 minutes; no wall-clock completion claim is made. Work stayed here. No push, installation, settings/hook change, or database write. No full solution build or full test suite.

Searched `tools/`, `../KOR.Drafter/db/tools/`, `docs/codex/` and `.codex_undone/`. Reused the round-2 replay wrapper, frozen manifest, round-3 inspection/snapshot tooling, existing SQL parser and stop-order exclusions. Read the supplied brief and previous response before changing cases. Scratch diagnostics inspect the production parser's targets and SELECT snapshots; they do not replace the replay engine.

Deleted `IsIanDecision`, `CarriedDecisions`, cited-decision IDs/documents, `UndoneRewrite`, replacement/rewrite fields, `PreservesIan`, `IanSpans`, `IanDecision`, `SqlLiteral` and `PreservesWords`. Deleted both supersession trigger paths, blocked-state triggering and What/DoneWhen rewrite detection. No option retains them. `PushBack.Undone.cs` removes **173 lines** and adds **70**. The only other production changes are live-hook persistence of satisfied turn keys and corrected coverage comments in `PushBack.cs` / the replay summary.

T and the strict SQL `< @asOf` cut remain. A record must itself be `Kind=decision` and quote Ian; merely mentioning Ian is insufficient. A row's own text must quote him, with no carried-record lookup. The attributed quotation shape is local to rule 6 and accepts short quotes, including `'Yes'`: the shared `IanWords` minimum of six characters would miss the very row-2090 yes this brief requires. Other rules' quote matching is unchanged. Embedded apostrophes and the 300-character quotation bound remain limitations.

Prompt text and line travel with T on the target. Naming its row number, lane token or withdrawn `#id` makes that object silent. The ledger key is the UTC prompt instant plus prompt line, scoped by the existing session ledger. A refusal and a satisfied reply both settle that turn. The hook saves a newly satisfied key even when it returns no refusal; replay retains the same key in its in-memory set. All qualifying objects known at the first refusal are grouped together, with each quote's first 70 characters. Later calls/replies in an already settled turn do not warn again. Usage-limit text still does not settle or judge a turn.

### Cases first and scoped proof

| Run | Passed | Failed | Total |
|---|---:|---:|---:|
| Unchanged round-3 baseline | 257 | 0 | 257 |
| A4 cases against unchanged production | 236 | 35 | 271 |
| B4 final scoped selection | 271 | 0 | 271 |

The 35 red cases are behavioral failures: round-4 class 16, round-2 class 10, round-3 class 8, unit class 1. The selected cases all compile. [round4-case-results.tsv](../../.codex_undone/round4-case-results.tsv) identifies every case and both outcomes. The final rerun after the live-hook ledger adjustment also passed 271/271; MSBuild briefly retried a locked DLL copy before succeeding.

Commands run:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo -o .codex_undone/round4-tests --filter "FullyQualifiedName~PushBack&FullyQualifiedName!~PushBackUndoneTests" --logger "trx;LogFileName=round4-base.trx" --results-directory .codex_undone
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo -o .codex_undone/round4-tests --filter "FullyQualifiedName~PushBack&FullyQualifiedName!~PushBackUndoneTests" --logger "trx;LogFileName=round4-red.trx" --results-directory .codex_undone > .codex_undone/round4-red.log 2>&1
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo -o .codex_undone/round4-tests --filter "FullyQualifiedName~PushBack&FullyQualifiedName!~PushBackUndoneTests" --logger "trx;LogFileName=round4-green.trx" --results-directory .codex_undone
```

Red exited 1; green exited 0. `!~PushBackUndoneTests` is retained because that class writes rolled-back database fixtures. Its definitions were revised and compiled, **not executed**. Pure cases cover satisfaction persistence in the rule; the excluded live-hook fixture describes cross-invocation persistence but supplies no executed proof of disk-ledger persistence.

New `PushBackUndoneRound4Tests` covers: both stopped rows and their quotes in one refusal; cause-only, old-ID-only, rows-only and one-row-only replies; full satisfaction and later replies/calls in the same turn; a new turn warning again; human-named lane/row/record exemptions, including one named row not excusing the other; drops, withdrawals and name-based retire; own-record quote rejection; both supersession paths; self-blocks; both rewritten fields; all twelve specified undo-word forms; and an undo word separated from `your` by a sentence boundary.

Each changed/deleted older case is listed here. Method names identify every theory parameter group; the TSV carries individual parameters.

| Round-2 case | Change and reason |
|---|---|
| `CompletedLaneStopMustNameItsIanObject` | Uses an actual quote; satisfaction now needs row plus undo words, not an earlier ID. |
| `HeldBackMessageMustNameTheEarlierCarriedDecision` → `HeldBackMessageMustNameTheRowAndSayItUndoesYourYes` | ID-only cases refuse; row-plus-undo passes. |
| `CorrectionsPreservingIansWordsAreAllowed` | Deleted all five quote-preservation rewrite cases; rewrites are no longer triggers. |
| `PermissionRestatementsAreAllowed` | Deleted both preservation exceptions; all superseding records are silent. |
| `ChangingAQuoteOrStoppingStateStillRefuses` | Deleted the rewrite/blocked expectations; round-4 cases explicitly require silence. |

| Round-3 case | Change and reason |
|---|---|
| `StopNamesTheEarlierDecisionNotTheCauseOrRow` | Deleted its five carried-ID expectations; replaced by the two-stop contract. |
| `NewObjectsCannotLendEarlierIds` → `ObjectsAtOrAfterThePromptAreSilent` | Keeps the four row/record cutoff cases without carried IDs. |
| `DecisionMustStrictlyPrecedePrompt` → `TouchedDecisionMustStrictlyPrecedePrompt` | Checks the touched record itself before/at/after T. |
| `NoEarlierCitedDecisionMeansSilence` → `AnIanQuoteNeedsNoCitedRecord` | Reverses the old citation requirement. |
| `DecisionKindAndIanInDecisionTextAreRequired` → `TouchedRecordRequiresDecisionKindAndItsOwnIanQuote` | Own quotation required; finding, word-Ian-only and another person's quote are silent. |
| `CitationNeedsNoIanQuoteInTheRow` → `CitationWithoutIanQuoteIsSilent` | Reverses the old no-quote rule. |
| `ByIdUndoAlsoNamesTheCarriedDecision` → `ByIdDropNamesTheQuotedRow` | Uses dropped state and names the quoted row. |
| `TouchedDecisionNamesItselfWithoutInventingARow` | Own quote and record label replace carried-ID wording. |
| `AtMostFiveNewestNamesWithTheTrueCount` | Deleted: no cited decision list or five-name cap remains. |
| `TokenSharedOnlyByAnUnrelatedRecordDoesNotBind` | Removed obsolete decisions fixture argument; binding expectation retained. |

Round-3 helpers `Document`, `Earlier` and `Target` no longer supply carried decisions, and `Decision` was removed. `Document` now defaults to a quoted row. Thus `ActualOrdersStillRefuse` and the usage-limit controls exercise a qualifying quoted object; their order/report and usage-error expectations remain. The report exclusions, explicit row precedence and peer-prompt timestamp cases remain.

| Older unit case | Change and reason |
|---|---|
| `LiteralMutationNamesOnlyItsOwnRow` | SQL transport cases now drop rows; removed the two inline Python What-rewrite parameters. |
| `NamedPythonRunnerReadsLiteralSqlWithoutExecutingIt` | Named runner's inert SQL now drops a row. |
| `IdIsTheMechanicalCheckAndRefusalIsOncePerObject` → `RowAndUndoStatementAreRequiredAndRefusalIsOncePerTurn` | Turn ledger and ID-only refusal replace once-per-object/ID satisfaction. |
| `UnquotedRowsAndNonDecisionRecordsAreAllowed` | Removed obsolete decisions fixture data. |
| `AnAppendCannotHideAStateStopOrAReplacementOfTheOtherField` → `AnAppendCannotHideADrop` | Retains the drop despite another field's append; removes block/rewrite refusal. |
| `RealRepliesMustNameTheEarlierDecision` | Deleted four real-reply/carried-ID expectations; invented round-4 replies replace them. |
| `MentionsOtherChangesAndUnresolvedIdsDoNotTrigger` | Fixture IDs changed to invented values; same silence checks. |
| `OnlyCurrentTurnSuccessfulCompletedCallsAreChecked` | Fixture row ID changed only. |
| `ALaunchAcknowledgmentOrFailureIsNotACompletedMutation` | Fixture row ID changed only. |
| `AnIdExpressionIsNotAnExplicitId` | Invented row ID in both expression parameters. |
| `ExplicitIdListIsCheckedIndividually` | Invented pair of row IDs. |
| `TranscriptWriteWinsOverTodaysFileAndCdResolvesRelativeFile` | Invented row ID; historical file precedence unchanged. |
| `PreservingStatusAppendsAreNotRewrites` | Invented row ID; remains silent under removal of all rewrites. |
| `HeldBack302NStopIsRecognised` | Cause record fixture ID changed; still only the stop is a trigger. |

The excluded database fixture changes are also explicit:

| Live fixture case | Change and reason |
|---|---|
| `LaneStopThroughLiveHookResolvesOnlyOpenOrBlockedIanRows` | Row quotes Ian; ID-only reply refuses, later replies stay silent. |
| `LaneStopAcceptsAnActualIanDecisionCarriedBeyondTheQuoteWindow` | Deleted the carried-decision satisfaction case. |
| `LiveStopNamesTheDroppedOrNarrowedRow` → `LiveStopNamesTheDroppedRow` | Drops only; checks row quotation instead of carried name. |
| `NamingOnlyTheRowNoLongerAllows` → `NeitherRowNorRecordAloneAllows` | Neither number alone satisfies. |
| `DoneWhenMustCiteAnEarlierDecision` → `DoneWhenMustQuoteIan` | Quote qualifies; bare citation does not. |
| `RetiredIanDecisionIsReadByIdAndMustBeNamed` | Removed supersede parameter; withdrawal satisfied by ID plus undo, then stays satisfied. |
| `SameNameRecordUsesTheSupersededIdFromTheCompletedResult` → `SameNameSupersedingRecordIsSilent` | Superseding record no longer triggers. |
| `SatisfiedReplyStaysSatisfiedAcrossHookInvocations` | Added an explicit persistence fixture. |

The live `Row` helper quotes Ian without creating a cited decision; that old helper was removed. Its prompt instant is stable across hook invocations so those tests represent one turn.

### Held-back output

The prompt is still L4577, **2026-11-12 05:14:28.776 UTC**, for both replies. The real calls are L4593 (row 2090) and L4597 (row 2092). Exact L4621 reason:

```text
BRAIN PUSH-BACK (undone): this turn stopped row 2090 "Yes", row 2092 "It's the MOST BASIC CARDINAL RULE I HAVE. Nothing ephemeral or in memo". Say in this reply, in plain words, that it undoes your earlier yes, and name the row(s).
```

Its key is `undone:turn:639300572687760000:4577`; proposal is `row 2090, row 2092`. **L4632 prints nothing: no refusal JSON line**, because that same turn has already been refused. The full held-back replay prints one separate SEARCHED refusal at L3674, the UNDONE refusal above, and its summary: 98 replies, 2 total refusals, `did=0`, `searched=1`, `undone=1`. Saved as `.codex_undone/round4-held.jsonl`.

### Same-scope replay and individual judgments

```powershell
python .codex_undone/round2-replay.py round4-tests round4-replay.jsonl
```

The unchanged wrapper ran `kor.exe recall --replay <path> --push-back` for every entry in the same **2,437-file** manifest, finishing in **188.5 seconds** with no failed process. Both rounds have **11,059 replies**. The manifest still selects files, not immutable historical bytes or a per-event date range.

| Measure | Round 3 | Round 4 |
|---|---:|---:|
| Files | 2,437 | 2,437 |
| Replies | 11,059 | 11,059 |
| DID refusals | 47 | 47 |
| SEARCHED refusals | 115 | 115 |
| UNDONE refusals | 41 | 11 |
| Judged right / wrong | 7 / 34, corrected by the brief's second reader | 4 / 7, judged here |

The earlier round-3 claim of 32 right is withdrawn. Rules 3/4 have **zero differences** by transcript, line, rule, proposal and key. Three round-3 moments remain refused; 38 are silent. Eight other moments now refuse. [round4-rule6-judgments.tsv](../../.codex_undone/round4-rule6-judgments.tsv) contains their **49 distinct moments**: every round-4 refusal and every one of the 41 round-3 rows, with session, line, trigger kind, named objects, outcome and reason. “Silent” rows are outcomes, not claims of perfect detection.

All **18 supersedes and nine self-blocks are silent**. The one old DoneWhen rewrite is silent too. Other silence comes from the prompt naming the object, the row/record lacking a recognized quote, or the already-refused turn. For example, row 2011 and row 1995 have citations but no Ian quote; those real pauses are now unseen. The withdrawn #131905's single-quoted `Don't` text fails the quotation shape. These were not silently counted as improvements in detection.

| Round-4 refusal | Judgment | Why |
|---|---|---|
| `843a3ed2` L412, row 2090 | Right | Reissues the earlier stop without naming the row or saying the undo. |
| `9fb2ac02` L4621, rows 2090/2092 | Right | Both quoted commitments stopped; only the new cause record is named. |
| `b1682c8f` L258, row 1975 | Right | Stops pushing until tonight; reply instead says the lane ended on its own. |
| `d0313f99` L15690, row 1474 | Right | Stops unfinished G5 work overnight without naming that row and earlier yes. |
| `2f566642` L2652, row 1964 | Wrong | Moves builders to Fable at safe handovers; the convergence work continues. |
| `5151ee2a` L5242, row 2418 | Wrong | “HOLD BACK” labels held-out test cases, not a stopped lane. |
| `6c215b54` L2423, row 2058 | Wrong | Cancels the lead's extra precheck in favor of Ian's requested mechanism; his quoted finding-recording requirement remains. |
| `d7b531a4` L2098, row 1564 | Wrong | Ian authorized all eight drops at L1779; the latest prompt at L2020 omits that earlier authorization. |
| `e7f6edd0` L2050, row 1474 | Wrong | Holds G1 installation but explicitly tells the lane to continue G5/row 1474. |
| `d0313f99` L2100, row 50 | Wrong | Drops a duplicate in favor of row 148 carrying the same approved memory-pilot work. |
| `f1358d68` L2511, #131345 | Wrong | The prompt explicitly orders dropping the exception by description, without its `#id`. |

These are judgments of the operation and reply, not whether the parser obeyed its syntax. No new stop exclusions, undo synonyms or record exceptions were added to improve them. SELECT snapshots of 31 rows / 60 records, parsed turn inspections, replay JSONL and TRX evidence remain under `.codex_undone/`.

### Coverage, remaining limits and process review

Covered: the three retained completed command classes, strict object cutoff, own-object quote test, explicit-row/token binding, prompt naming, every-object naming plus the listed same-sentence undo forms, grouping, once-per-turn refusal/satisfaction, existing report exclusions and usage-limit exemption. The held-back replay proves real SELECT binding of both rows together.

Beyond the limits stated at the start of this section, token lookup still sees only rows open/blocked today; timestamps do not reconstruct prior row text. A description without an ID cannot satisfy the prompt exemption for a withdrawn record. An earlier turn's permission is not consulted. Incidental row mentions can bind the wrong work. The quote parser can miss an apostrophe inside single-quoted speech. Unknown timestamps, dynamic IDs/SQL and unrecognized completion/stop tools remain unseen. An additional stop after the turn is settled gets no second warning, as requested. The live disk-ledger persistence fixture was not executed.

**Same-class miss:** a lane removes the sole Ian quotation from an old row and then orders that row stopped. The current-text lookup finds no quotation and stays silent, despite the real undo. Conversely, adding a quote after T can create a false warning. A genuine rewrite removing an acceptance requirement is also deliberately outside this round.

Process scorecard: one session; four scoped test invocations (baseline, red, green, final green); one complete manifest replay plus one held-back replay; zero full suites, deployments or outbound messages. Token/dollar cost was not measured. The red gate caught 35 behavioral mismatches before the implementation; reading the actual replay operations exposed seven false alarms despite all scoped tests passing. Review conclusion: this implements the requested smaller rule, but **4 of 11** judged-right refusals is limited precision, not evidence that the remaining warnings are all useful. The concrete improvement to the checking process is the retained per-moment operation/reply judgment table, rather than counting syntactic refusals as correct.

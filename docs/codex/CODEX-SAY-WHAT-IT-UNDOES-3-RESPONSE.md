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

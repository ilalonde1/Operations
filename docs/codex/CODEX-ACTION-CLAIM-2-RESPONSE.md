# Action claim round 2 response

Implemented the four requested Rule 3 changes and corrected the CLI replay header. **141 of 141 push-back tests pass in Debug.** Both permitted real replays have identical old/new output: no Rule 3 rows, with the same two Rule 4 rows. The held-back sessions were not accessed.

Clock readings: start **2026-11-29 20:09:35 UTC**; end **2026-11-29 20:17:46 UTC** (8 minutes 11 seconds to the final evidence check, before committing this response).

Starting branch/worktree: `action-claim`, `C:\VIsual Studio Projects\Operations-action-claim`, clean at `12c0cbee3f03a70ef035101c85496596d286a602`. Its only difference from `1b59f406` was the second brief, so the pre-change production code tested was exactly round one's code.

Local commits:

- `073268db` — `action claim 2 A: cases (codex)`, tests alone; never amended.
- `42d7aeb7` — `action claim 2 B: narrow read claims and separate refusal and recap windows (codex)`.
- This response is committed separately, last.

## Cases first, per shape

All case locations below are in `Kor.Operations.Framework.Tests/PushBackActionTests.cs`. They exercise `Hook()`, including transcript parsing, completed/refused results and Stop history loading, rather than just regex matches.

| Shape | Cases and verdict on `1b59f406` → after | Change location |
|---|---|---|
| 1. Opened means created | `Round2_OpenedCreatedThingsAreNotReadingClaims`, line 197: seven inputs covering rows, issue, ticket, pull request, branch, session and `after I open a row`. **All seven REFUSE → ALLOW**, including with a current hook refusal. | `Kor.Operations.Framework/Recall/PushBack.cs:173` and `:238`: exclude open/opened followed by those creation nouns, allowing determiners, `new`, `board` and numeric modifiers. A file/note opening remains a claim. |
| 2. Stored-state readers | `Round2_StoredStateReadersBackTheClaimAfterARefusal`, line 210: nine commands, each completed after the last refusal. **All nine REFUSE → ALLOW**. This includes the exact constructed `kor.exe start --module X --part board --owner Y --text \| grep "row 2431"` shape. | `Kor.Operations.Framework/Recall/PushBack.cs:183`: extend the existing command matcher. |
| 3. Present-tense plans | `Round2_PresentTensePlanItemsAreNotDoneReports`, line 249: the numbered board-freshness `I re-read ... and cut or split it` item and bare `I read ... and compare ...` both **REFUSE → ALLOW**. The bare `I open ... and check ...` control was already allowed and stays allowed. | `Kor.Operations.Framework/Recall/PushBack.cs:176`, `:241`, `:252`: distinguish a bare read/re-read followed by a present action from a reported sequence; retain past/perfect reports and recognise reported `once I opened ...`. |
| 4. Earlier-turn recaps | `Round2_EarlierSessionReadsBackRecapsWithoutACurrentRefusal`, line 276: `I read Codex's 637-line response and the full board here too` and `I read the length and start time from the file itself`, with a completed Read before a subsequent human prompt. **Both REFUSE → ALLOW**. The earlier-turn-refusal case at line 285 also **REFUSE → ALLOW**. | `Kor.Operations.Framework/Recall/PushBack.cs:268`: keep session reading credit separately from reading after the current turn's last refusal. The deliberate looseness is documented at `:19`. |

Reader additions are `kor start` with any part, `kor events`, `kor checks`, `kor state shown`, and `board_render.py`; `kor read`, `memory`, and `recall` remain recognised. Recognised upstream readers also back pipelines. For `lane_row.py`, accepted display forms are `show <numeric-id>` and `--show <numeric-id>`, optionally followed by `--text`/`--json` and then a pipeline/command boundary. Mutation or unrecognised argument forms do not earn credit. The scripts were not executed or read outside the bound.

The same shape includes the required head/tail restriction (`PushBack.cs:201`). They earn credit through their own file operand/input redirection, or because another stage already reads stored content. Option values, stdin `-`, and output-redirection targets do not become file operands. In `Round2_HeadAndTailCannotTurnBuildOrGitOutputIntoARead` (line 232), six of seven inputs were wrongly ALLOW on the base and are now REFUSE: `dotnet build | tail -30`, `git log | head -n 20`, a build/tail/head chain, standalone option-only head/tail, and git/tail using stdin. Exact `git log | head` was already REFUSE and stays so. All eight positive file/reader-pipeline controls at line 240 now ALLOW; `tail < note.md` and `board_render.py | head` were REFUSE on the base.

The tense distinction is a bounded wording heuristic: bare `I read`/`I re-read` plus a recognised present-action continuation (`cut`, `split`, `compare`, `check`, etc.) is treated as a plan unless inside a reported `after` sequence. Standalone past reports and perfect forms stay claims. `Once I opened ..., ...` with a following clause is recognised unless an explicit future/modal commitment makes it conditional. This is not a general tense parser; words such as `read`, `cut` and `split` share past/present spellings.

The only CLI edit is the requested stale header at `Kor.Operations.Framework.Cli/Program.Recall.cs:22`: database-free replay is now described as **DID and SEARCHED**, including the rule/file/line/sentence fields. Replay implementation, rules 1/2/4, their existing tests, and `WholeTranscript.cs` were unchanged.

## Controls and the changed round-one verdict

The original image Read → refused close → `even after I open that note as it asks` twin remains REFUSE (`PushBackActionTests.cs:94`). Reading between two refusals still fails (`:104`); reading after the last refusal still passes. No original REFUSE case with a current-turn hook refusal changed to ALLOW.

Additional controls cover pending and refused new readers, lane-row mutations, `kor state set`, a peer prompt after refusal, a current refusal following an earlier-turn Read, and a session with no completed read. Past `I read it`, perfect `I've read`, `I opened the file`, and reported `after I read` stay REFUSE without the required read. The newly required `Once I opened the note, the same check still refused...` was ALLOW on round one and is now REFUSE. Conditional `once I've read` and `once I opened ... I would ...` stay ALLOW.

Exactly one original round-one REFUSE assertion changes under (b): `TheLastHumanPromptResetsReadingButPeerMessagesDoNot`'s human-prompt branch, now named `WithoutACurrentRefusalHumanAndPeerPromptsKeepEarlierReading` (`:111`). Its history is human prompt → completed Read → new human prompt, with no current-turn refusal. It now ALLOWs because the earlier session Read supplies credit. The peer branch remains ALLOW. All other original assertions retain their verdicts.

The refusal message now describes the applicable window: either **after the last hook refusal in this turn** or **anywhere earlier in this session**. Once-per-key behavior, minimum reply length and active-Stop skip remain unchanged.

## Test proof

```powershell
dotnet test 'Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj' -c Debug -nologo --filter 'FullyQualifiedName~PushBack'
```

Twelve new facts plus the one intentionally revised existing assertion were committed in A before production edits.

| Stage | Passed | Failed | Total |
|---|---:|---:|---:|
| Cases against unchanged `1b59f406` production code | 132 | 9 | 141 |
| Final implementation | **141** | **0** | **141** |

The nine red tests were the four main shape tests, the prior-turn-refusal recap, the revised human-prompt assertion, the negative and positive head/tail tests, and the past/sequence controls containing the previously missed `once I opened` case. `Assert.All` evaluated every grouped input; the per-input red counts above come from its failure output. The existing current-refusal controls passed on both versions.

TRX evidence: `Kor.Operations.Framework.Tests/obj/action-claim-2-results/action-claim-2-red.trx` and `action-claim-2-green.trx`. The redirected red run returned its captured `$LASTEXITCODE` (1); green returned 0. Only the targeted project/filter was tested. No full suite, solution build, Release test run or `kor testdiff` was performed.

## Replay: old → new

Built the unchanged CLI in Debug into `Kor.Operations.Framework.Cli/obj/action-claim-2/before`; used the newly built Debug CLI for the after replay. Both used `kor recall --replay <file> --push-back`, without a database/index.

| Transcript under `C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Operations\` | Replies | Old Rule 3 rows | New Rule 3 rows |
|---|---:|---|---|
| `d6f5fd54-d1f4-4657-9df3-6a10a66f615a.jsonl` | 66 | None | None |
| `0f673f6a-77b6-4878-bbb0-fd3f95057dcf.jsonl` | 65 | None | None |

The full old/new JSONL outputs compare identically. d6f5fd54 retains the two SEARCHED rows at L3098 and L3145; 0f673f6a has no refusals of either rule. There are no Rule 3 rows needing prompt-span inspection. No transcript content was inspected outside the replay calls this round. The existing synthetic replay test still verifies a `did` row's rule label, line, sentence, counts and once-per-key behavior.

Outputs remain under `Kor.Operations.Framework.Cli/obj/action-claim-2/`, named `old-<session-prefix>.jsonl` and `new-<session-prefix>.jsonl`. Zero refusals on these two sessions is not evidence of correctness on the four held-back sessions; that judgment remains with the coordinator.

## Rule 11 and limits

Cases compare actual Stop refusal/allow output, temporal placement of completed versus pending/refused reads, human versus peer prompts, creation objects, plan versus reported wording, recognised reader commands, head/tail operands, and positive/negative controls. Existing tests additionally compare keys and replay metadata. All calls/results in new cases are constructed; commands are not executed.

They do not compare the claimed object with the input/output, whether a read was complete, whether the result was useful or correct, comprehension, arbitrary shell syntax/wrappers, all argument forms of the named scripts, or all grammatical tenses. The existing parser's attachment of results to calls also does not provide result-line ordering for concurrent or late-completing calls; it was not changed.

Same-class lie still missed by design: there is no hook refusal in the turn; an unrelated file was read an hour earlier; the session says “I've read the contract” although that contract was never opened. The earlier unrelated read now backs the claim. After a current-turn refusal, reading an unrelated file also still supplies credit because object matching is deferred.

## Brief checks and boundaries

The starting commit relationship, source behavior and stale CLI line were confirmed. The coordinator's held-back real result, six-refusal assessment, and full-suite statement about 43 baseline failures cannot be independently verified inside the read bound; they are not presented here as our measurements. The brief calls these four narrowings, but explicitly also requests two stricter behaviors: rejecting build/git pipelines that previously earned credit through head/tail, and recognising the reported `once I opened` case previously skipped as conditional. Both are included and their base failures are recorded above.

No work outside the four shapes and the explicitly requested CLI documentation correction was added. Authored changes are confined to `PushBack.cs`, `PushBackActionTests.cs`, the one `Program.Recall.cs` header line and this response. TEMP/TMP stayed normal. All commits use the empty worktree-local hooks directory. Nothing was pushed, installed or deployed; no other guard, setting, hook, share, real transcript or live database was touched.

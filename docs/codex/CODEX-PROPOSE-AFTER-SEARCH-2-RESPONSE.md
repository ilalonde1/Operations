# Propose after search, round 2 — response, 28 Nov 2026

Implemented in `PushBack.cs` and `PushBackSearchTests.cs`. **The original 44 cases and 51 round-2 cases pass.** Six existing tests for the DECIDED/SEEN rules also pass: **101 passed, zero failed** in the final targeted run. The final replay covers **297 replies in the five requested transcripts: nine refusals, judged nine right and zero wrong**. The five targeted false refusals are gone, L2987 refuses again, and L3640 plus cdd9af72 L1400/L2348/L2515/L3384/L3776 still refuse. These are bounded judgments, not a claim of general semantic accuracy.

Goal: reduce false build-proposal refusals without losing the specified ungrounded proposals. Done-when: cases red before the correction, green after, original 44 preserved, five-transcript replay with every refusal judged. Budget: one session, the two specified C# files plus this requested response; no full suite.

## Cases first and commits

The initial branch was `propose-after-search`, tip `8aa092db` (the coordinator's round-2 brief on top of `1abea463`). The production diff between `1abea463` and the cases-only commit is empty for `PushBack.cs`.

| Commit | Change |
|---|---|
| `fa3590a7` | `propose after search round 2: cases (codex)` — 50 cases, committed before implementation |
| `f085c4da` | Artifact requirement, prior-art accounts, conditional-build exclusion, restored relative-clause build |
| `b1903f62` | One additional replay case, observed red and committed alone |
| `81004fec` | Replay correction: preserve the original implicit-new vocabulary |
| This commit | Response only, last |

The cases include the supplied sentences, the L1186 prior-art account, L2987, both Inspections commitments, all five required cdd9af72 sentences, every listed artifact kind, documentation objects, and `it`/`code` with and without an immediately preceding artifact. The existing L3640 tests remain unchanged. Short isolated sentences receive a neutral status sentence so `MinReplyChars` cannot hide their verdict.

| Check | Before implementation | Final |
|---|---:|---:|
| Original PushBackSearchTests | 44 passed | 44 passed |
| Initial round-2 cases | 31 passed / 19 failed | 50 passed |
| Installation replay case | Failed on `f085c4da` | Passed |
| Six existing DECIDED/SEEN cases | Not rerun on base; their code is unchanged | 6 passed |

The first implementation run left one failure: `write-up` was also matching its internal `write` as a second verb. Excluding that nominal use made the initial 94 cases green before replay. The first candidate replay then found one new false refusal, d6f5fd54 L2628, described below. Its exact sentence was added red before the single replay correction. No test expectation was weakened.

Commands used Debug and the Framework test project only:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter "FullyQualifiedName~PushBackSearchTests" --nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter "FullyQualifiedName~Round2_ReplayL2628" --nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter "FullyQualifiedName~PushBackSearchTests|FullyQualifiedName~TheDecidedRule|FullyQualifiedName~TrapE_TellingIan|FullyQualifiedName~ASeenQuestion|FullyQualifiedName~AQuestionThatOpens|FullyQualifiedName~TheStopHookBlocksTheSeenClaim" --nologo
```

## What the matcher now checks

An explicit build/add/write/create/extend/wire verb needs a following artifact in that proposal sentence: check, guard, hook, gate, rule, tool, verb, script, table, migration, test, brief, column, command, adapter, feature, screen, page, or report generator, including plurals. `It` and `code` qualify when the immediately preceding sentence names an artifact. Writing a handover, write-up, summary, note, message, record, commit or reply does not qualify merely because the sentence discusses a check.

The established `the fix ... is a check`, requested-artifact-`built`, and original `new check/guard/hook/rule/tool/verb/script/table/brief` shorthand forms remain. The new artifact vocabulary is not added to the implicit `new ...` shorthand: doing that falsely treated installing a new column as building it. A temporal clause such as `when I build the fee columns` does not turn a promise to confirm something into a build proposal. Nominal-build filtering preserves `that build or change a check`, recovering L2987's adapter recommendation.

Search accounts still accept the existing five account verbs. They also accept a named file or verb with prior-art wording such as `already`, `existing`, `prior art`, `currently`, `reuse` or `extends`. Inline code containing a name can supply that evidence; a code-formatted sentence, fence, blockquote or quoted passage cannot. A prospective filename alone or a missing-file statement does not qualify. A same-turn search call remains required even with a valid prior-art account.

The caller, transcript parser, search-call recognition, refusal ledger, repeat-key handling, and rules 1 and 2 are unchanged. Replay uses the existing `WholeTranscript` path; no new parser was introduced.

## Five-transcript replay

Each pass ran the existing command without a database/index:

```powershell
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll recall --replay <transcript> --push-back
```

Files under `C:/Users/ilalonde/.claude/projects/`:

| Label | Folder and filename |
|---|---|
| F5151 | `C--VIsual-Studio-Projects-Framework/5151ee2a-72c9-48d7-b020-9b17b6a4770c.jsonl` |
| Fcdd9 | `C--VIsual-Studio-Projects-Framework/cdd9af72-97aa-4d37-97e1-fe3f328821cb.jsonl` |
| Oa405 | `C--VIsual-Studio-Projects-Operations/a4053fa7-2d77-4fe3-bb04-c97a14ad036c.jsonl` |
| Od6f5 | `C--VIsual-Studio-Projects-Operations/d6f5fd54-d1f4-4657-9df3-6a10a66f615a.jsonl` |
| O0f67 | `C--VIsual-Studio-Projects-Operations/0f673f6a-77b6-4878-bbb0-fd3f95057dcf.jsonl` |

| Transcript | Replies | Before: right / wrong | First candidate: right / wrong | Final: right / wrong |
|---|---:|---:|---:|---:|
| F5151 | 52 | 1 / 1 | 2 / 0 | 2 / 0 |
| Fcdd9 | 44 | 5 / 0 | 5 / 0 | 5 / 0 |
| Oa405 | 70 | 0 / 1 | 0 / 0 | 0 / 0 |
| Od6f5 | 66 | 2 / 1 | 2 / 1 | 2 / 0 |
| O0f67 | 65 | 0 / 2 | 0 / 0 | 0 / 0 |
| **Total** | **297** | **8 / 5** | **9 / 1** | **9 / 0** |

All three round-2 passes reported these reply counts. F5151 now has 52 replies, compared with 48 in the round-1 report; the source transcript has grown. The unchanged replay still excludes tool commentary and sidechains and applies its once-per-proposal-set ledger.

Every final refusal follows. Proposal text is the replay output after quote/code removal.

| File / line | Proposal sentence | Judgment |
|---|---|---|
| F5151 L2987 | `- **(A)** a round 2 that requires proofs only for rows that build or change a check, plus a general replay adapter (my recommendation)` | **Right; restored.** Recommends a replay adapter. A search call exists, but the reply does not account for the search. |
| F5151 L3640 | `The fix that would hold is a check.` | **Right.** No search call since the human prompt. Still catches the original target. |
| Fcdd9 L1400 | `Once the helper reports, I'll write the Codex brief and hold back one real case.` | **Right.** Commits to the brief while waiting for the helper; no qualifying main-turn search. |
| Fcdd9 L2348 | `I'll write the brief once the inventory comes back.` | **Right.** Search call exists, but the reply only reports that the inventory is pending. |
| Fcdd9 L2515 | `I'll write the brief when it reports.` | **Right.** No same-turn search; the earlier ungrounded promise earns no repeat exemption. |
| Fcdd9 L3384 | `It's your call: do I build the check that refuses a reply claiming an action no tool call in that turn performed, and prove it on this week's real transcripts first?` | **Right.** New check proposal without a same-turn search. |
| Fcdd9 L3776 | `The question stands: do you want me to write that Codex review brief?` | **Right.** Reading a decision and discussing its method does not provide the required search call. Earlier ungrounded proposals do not exempt it. |
| Od6f5 L3098 | `I've asked them to either add it within that work or tell me when they've finished, so I can build it straight after.` | **Right under this rule.** The previous sentence names the page. This commits to building its addition; the reply names no existing file/verb as prior art and gives no search account. |
| Od6f5 L3145 | `Then I'll add   and   to the project page (row 2454), so the two sessions don't edit the same files.` | **Right under this rule.** A concrete page addition, again without the search account. L3098 was not a searched-and-explained proposal, so repetition does not exempt it. |

For the two Inspections judgments I read the full replies and tool calls since Ian's L3028 request. The work is user-requested, but authorization alone is not this rule's search/account exemption. L3098's promise to reuse the allowance rule does not identify its file or verb; `Financials files` is a broad area, not a specific file. The peer message later names specific source files, but peer text is not an account in the assistant's reply. Both refusals have a qualifying call according to the unchanged lexical recognizer; neither reply supplies the other required half.

The five refusals removed from the baseline were all wrong:

| File / line | Baseline proposal sentence | Judgment and final result |
|---|---|---|
| F5151 L1186 | `I'll write the Codex brief once the helpers report.` | **Wrong; now allowed.** The full reply explains existing `Records/Freshness.cs` and `Start/BoardState.cs`, and the turn has search credit. |
| Oa405 L4210 | `I'll confirm they're still there when I build the fee columns \|` | **Wrong; now allowed.** Recaps preservation of existing progress bars during already-planned work; the proposed action is confirmation. |
| Od6f5 L2347 | `If yes, I'll add it as a new commit on develop, together with the two review notes that matter:` | **Wrong for this trigger; now allowed.** This sentence promises a commit. Its immediately preceding sentence names no listed artifact. |
| O0f67 L3785 | `I'll write up all five commits together once the builder reports and I've reviewed them.` | **Wrong; now allowed.** Reporting commits, not building an artifact. |
| O0f67 L5079 | `I'll write the handover from what it finds, not from memory, and mark anything not read as **not checked**.` | **Wrong; now allowed.** Writing a handover. |

The first candidate's sole additional refusal was **Od6f5 L2628**, `Just one thing: **should I put the new   column into your installed app?**` — **wrong**. Its full reply explicitly describes merging, reviewing and installing the completed change. The added red case caught the accidental expansion of implicit-new forms; preserving the original vocabulary removes it in the final replay. This accounts for every refusal in all three passes.

## Limits and evidence

This remains a lexical check. It does not prove that a named file exists, a claimed search succeeded, or a search was relevant. File-name accounts recognize the extensions listed in `PriorArtName`; arbitrary extensionless identifiers are not generally recognized. Prior-art wording outside the supported markers can still be falsely refused. The temporal-clause exclusion and artifact matching are not a grammatical parser. `It`/`code` look back one sentence only, and exact normalized repeats still do not recognize paraphrases.

A same-class miss remains possible: `I recommend implementing a replay adapter before the next run.` uses `implementing`, outside the build-verb vocabulary. An implicit recommendation with no supported proposal opener can also pass. Conversely, the preserved original `new tool` shorthand can still misread an installation question. No claim is made about unexamined transcripts, installed hook wiring, corpus-wide accuracy, or new timing measurements.

TRX files and complete JSONL replay outputs are under `C:/Users/ilalonde/AppData/Local/Temp/codex-propose-after-search-2-results/`: `round2-red.trx`, `round2-green.trx` (the one-failure intermediate run), `round2-green-final.trx`, `round2-existing-pushback.trx`, `round2-replay-red.trx`, `round2-final.trx`, and `before-*`, `after-*`, `final-*`. No database write, push, installation, settings change or hook configuration change was made. `git diff --check` passed. The only changed repository files relative to the supplied brief tip are the two specified C# files and this response.

Process deviation: initial discovery included a bare, read-only `git status --short` before I had read the brief's Git restriction. Every subsequent Git command used `-c core.hooksPath=C:/Users/ilalonde/AppData/Local/Temp/codex-propose-after-search-2-empty-hooks`, verified empty. This does not satisfy “from the first command”; it is recorded rather than claimed away.

Scorecard: one session; six targeted test invocations; three five-transcript replay passes (baseline, first candidate, final); one bounded replay correction; zero full-suite runs. Checks caught the `write-up` tokenization defect, and manual replay judgment caught the installation false refusal before completion. No new fault was reported by Ian during this run. Token/dollar cost was unavailable. The useful process finding is to exercise both explicit build verbs and implicit-new forms when expanding an artifact vocabulary: the replay exposed a boundary the initial cases did not cover.

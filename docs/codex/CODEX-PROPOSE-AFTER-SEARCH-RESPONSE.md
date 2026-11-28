# Propose after search — response, 28 Nov 2026

Rule 4 is implemented in the existing Stop path. The actual 5151ee2a L3640 reply is refused, both in the test and through `dotnet kor.dll recall --hook --push-back` with the real transcript prefix through L3640. Adding a same-turn Grep and an account of the search allows it. The bounded correction round is finished: **44 new cases pass; the final replay has 8 refusals, judged 6 right and 2 wrong.** Those remaining wrong refusals and a real missed proposal are described below. This is not evidence of general enforcement without false alarms.

Goal: apply office rule 1 to build/add proposals in replies. Done-when: red/green cases, bounded replay with every refusal judged, existing push-back checks preserved. Budget: this session, two production C# files and their tests, one replay correction. No full suite, push, install, settings/hook edits, or database writes were performed. Existing Recall tests read the real database; new tests and rule-4 replay use no database.

## Changes and commits

| Commit | Content |
|---|---|
| `dfb1e3df` | `propose after search A: cases (codex)` — tests alone, before implementation |
| `a44239a7` | `propose after search B` — rule and caller/replay |
| `131fa4ac` | Nine replay correction cases, committed red |
| `7d4d917e` | The single replay correction |
| This commit | Response only, last |

The worktree and branch were as requested. Its initial tip was `d6ff4709`, with only the brief added since `43d3d399`. `git diff 43d3d399 dfb1e3df -- Kor.Operations.Framework Kor.Operations.Framework.Cli` is empty: the red run tested production code identical to the requested base. I preserved the supplied commits. The initial discovery included a bare, read-only `git status --short` before I had read the brief; every subsequent Git command used `-c core.hooksPath=C:/Users/ilalonde/AppData/Local/Temp/codex-propose-after-search-empty-hooks`. No hook configuration was changed.

`PushBack.Decide` now accepts transcript events. `Program.Recall.cs` reads them with `WholeTranscript.ReadAll`, excluding the current reply and later events. Only a human prompt resets same-turn search credit. The existing parser owns tool-result handling, tool IDs, sidechains and prompt origins. Rule 1's `Proposal` expression and record matching are unchanged; rule 2 still runs first. Existing rules can therefore refuse before rule 4 gets its turn.

A rule-4 refusal uses one SHA-256 key for the sorted, distinct, normalised set of new proposal sentences. This avoids refusing a second sentence of the identical reply on the next Stop. The existing session ledger and `stop_hook_active` early return remain in use.

## Forms supported and limits of the match

| Area | Supported |
|---|---|
| Proposal opening | Existing `IsProposal` forms, plus `the fix that would hold`, `I'll` / `I will`, `I can/could`, `we should/could/can`, `let's/let us`. Rule 4 has its own extension. |
| Build/add action | `build/building`, `add/adding`, `write/writing`, `create/creating`, `extend/extending`, `wire/wiring`; a new check/guard/hook/rule/tool/verb/script/table/brief; `the fix [that would hold] is a check` and equivalent listed nouns; asking whether a listed artifact should be built. |
| Tool evidence | `Grep`, `Glob`; simple Bash/PowerShell `grep`, `rg`, `findstr`, `ls`, `dir`, `Get-ChildItem`, `Select-String`, `git grep`, `git log -S`, `kor recall`, `kor memory`; visible `SELECT ... FROM` through recognised SQL runners or SQL/query tools. |
| Reply evidence | A sentence with `searched`, `looked`, `grep`, `found` or `checked` followed by an object; negated accounts do not qualify. Both this and a same-turn search call are needed. |
| Exclusions | Quoted text, Markdown blockquotes, inline code, backtick/tilde fences, recognised negated proposals, replies shorter than 60 characters, and nominal uses such as `the test build`. |
| Repeat exemption | The proposal sentence must match a prior searched-and-explained proposal after lowercasing and normalising punctuation/spacing. All current proposals must qualify; adding another proposal removes the exemption for that new sentence. |

The repeat rule is deliberately lexical, not a claim to recognise paraphrases. Search relevance, successful execution, complete output and truthful narration are not established. A failed or irrelevant search call can count. `Read` alone, `Write` containing a search command, and a plain `echo 'rg ...'` do not count. Shell aliases, arbitrary scripts hiding their SQL, `git -C ... grep`, complex shell syntax and natural-language paraphrases are not generally supported. SQL requires a visible `FROM` clause. Quotation/code removal also removes code-formatted search objects, which can make a terse otherwise-valid account fail.

## Red and green evidence

All commands used Debug and only `PushBackSearchTests`, `BrainRecallTests` and `RecallTests` in `Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj`.

| Check | Before | After |
|---|---|---|
| L3640, verbatim reply and its human prompt, zero calls | Fails: no refusal | Passes: SEARCHED refusal |
| Same reply + Grep + searched/found sentence | Passes | Passes |
| Question to Ian without build word | Passes | Passes |
| Quoted proposal | Passes | Passes |
| `I am not proposing a new tool` | Passes | Passes |
| Initial new class, including call types, narration-only, old-turn/sidechain search, repeats, short/code/quoted replies and once/active behaviour | 22 failed / 13 passed | 35 passed |
| Single correction round: eight false-trigger sentences and the reply hidden by Stop feedback | 9 failed on `a44239a7` | 9 passed |
| Final new class | — | 44 passed |
| Existing Recall classes | 57 passed / 1 failed | Same 57 passed / same 1 failed |
| Final combined filter | — | **101 passed / 1 pre-existing failure**, 102 total |

The unchanged failure is `BrainRecallTests.TheHookBringsAWorkedJobsNamingRowsAndTheStandingAsksAsOneLine`, line 144: it expects `board row 1934 [` in live recall output. It failed before implementation and after it. Existing decided/seen push-back tests pass. I did not change the live data or weaken the assertion.

Commands actually run included:

```powershell
dotnet test "Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj" -c Debug --filter "FullyQualifiedName~PushBackSearchTests" --nologo
dotnet test "Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj" -c Debug --filter "FullyQualifiedName~PushBackSearchTests.Replay" --nologo
dotnet test "Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj" -c Debug --no-build --filter "FullyQualifiedName~PushBackSearchTests|FullyQualifiedName~BrainRecallTests|FullyQualifiedName~.RecallTests" --nologo
```

## Bounded replay and every judgment

`dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll recall --replay <path> --push-back` runs rule 4 independently, without the database/index, and prints JSON for every refusal: transcript, original line, proposal sentence and reason, followed by counts. The ordinary recall replay also supplies transcript history to `Decide`. Both use `WholeTranscript`; no second transcript parser was added.

Only these three main-session files were replayed:

| Short name below | File under `C:/Users/ilalonde/.claude/projects/` | Last reply line | Parsed events |
|---|---|---:|---:|
| F5151 | `C--VIsual-Studio-Projects-Framework/5151ee2a-72c9-48d7-b020-9b17b6a4770c.jsonl` | 4206 | 468 |
| Fcdd9 | `C--VIsual-Studio-Projects-Framework/cdd9af72-97aa-4d37-97e1-fe3f328821cb.jsonl` | 4477 | 486 |
| Oa405 | `C--VIsual-Studio-Projects-Operations/a4053fa7-2d77-4fe3-bb04-c97a14ad036c.jsonl` | 6308 | 716 |

The saved pre-change prefixes and the final source files have identical parsed events (line/kind/tool/input/output compared: zero differences in each). Text immediately before a tool call is treated as tool commentary. Adjacent text events are retained as separate possible Stop attempts, including replies subsequently rejected by another hook. That fixes the initial replay's omission of L3640 behind its Stop-feedback retry. Replay applies the rule's once-per-key ledger; it does not claim these are eight newly delivered user-facing blocks in the full hook stack.

First replay, before correction: **131 replies, 13 refusals: 5 right, 8 wrong**. These are all thirteen, with the proposal text emitted by the replay (code/quotes are stripped by the matcher).

| File | Line | Proposal sentence | Judgment |
|---|---:|---|---|
| F5151 | 2987 | - **(A)** a round 2 that requires proofs only for rows that build or change a check, plus a general replay adapter (my recommendation) | **Right.** Recommends building an adapter; reply lacks an account of the search. |
| Fcdd9 | 1400 | Once the helper reports, I'll write the Codex brief and hold back one real case. | **Right.** Proposes the brief before the helper's search result; no qualifying main-turn search. |
| Fcdd9 | 2348 | I'll write the brief once the inventory comes back. | **Right.** A call exists but no account of what was searched/found. |
| Fcdd9 | 3384 | It's your call: do I build the check that refuses a reply claiming an action no tool call in that turn performed, and prove it on this week's real transcripts first? | **Right.** Proposes the check without a search in that human turn. |
| Fcdd9 | 3739 | Do you want the count done before anything else is built? | **Wrong.** Asks to measure before building; does not propose the build. |
| Fcdd9 | 3776 | The question stands: do you want me to write that Codex review brief? | **Right.** No qualifying same-turn search; the earlier wording at L3756 also lacks a searched proposal/account, so no repeat exemption. |
| Oa405 | 3316 | Tell me when it's closed and I'll start the test build. | **Wrong.** Launching an existing executable. |
| Oa405 | 3441 | The fix is written but not built yet: the app you have open locks the build. | **Wrong.** Reports completed source work and a compile blocker. |
| Oa405 | 3601 | **If you'd rather stop switching between two copies:** I can put today's build into your own install at , on your PC only. | **Wrong.** Installing an existing binary. |
| Oa405 | 5056 | Download that and save it in , and I'll check every point against the build. | **Wrong.** Checking against an existing binary. |
| Oa405 | 5074 | If the transcript is in your Teams chat with Jim, download it and I'll go through every point against the build. | **Wrong.** Reviewing existing work. |
| Oa405 | 5793 | When you say go, I'll run the install and check the installed app is the new build. | **Wrong.** Installing/checking an existing binary. |
| Oa405 | 5928 | I can't make you the product work any other way than by building more blocking gates | **Wrong trigger.** `I can` was matching inside `I can't`. The full reply also contains implicit proposals in its numbered list; this refusal did not identify those. |

The correction excludes nominal `build` uses, narrows passive `built`, stops `I can` matching `I can't`, and retains the pre-feedback reply in replay. The nine corresponding tests were observed red before this change. There was exactly one production correction round and one subsequent bounded replay.

Final replay: **162 replies, 8 refusals: 6 right, 2 wrong**. The larger reply denominator comes from retaining adjacent Stop attempts, not expanding to more transcripts.

| File | Replies | Refused | Right | Wrong |
|---|---:|---:|---:|---:|
| F5151 | 48 | 2 | 1 | 1 |
| Fcdd9 | 44 | 5 | 5 | 0 |
| Oa405 | 70 | 1 | 0 | 1 |
| Total | 162 | 8 | 6 | 2 |

| File | Line | Proposal sentence | Judgment |
|---|---:|---|---|
| F5151 | 1186 | I'll write the Codex brief once the helpers report. | **Wrong.** The reply explicitly identifies `Records/Freshness.cs` and `Start/BoardState.cs` as prior art and explains their behaviour. The keyword-based account recogniser rejects this useful account because it lacks its five verbs. |
| F5151 | 3640 | The fix that would hold is a check. | **Right.** The exact target case: no tool calls since human prompt L3633. |
| Fcdd9 | 1400 | Once the helper reports, I'll write the Codex brief and hold back one real case. | **Right.** Same reason as first replay; still waiting for the search result. |
| Fcdd9 | 2348 | I'll write the brief once the inventory comes back. | **Right.** Search call without an account in the reply. |
| Fcdd9 | 2515 | I'll write the brief when it reports. | **Right.** No same-turn search. Earlier L2348 was not a searched-and-explained proposal, so repeating it does not earn the exemption. |
| Fcdd9 | 3384 | It's your call: do I build the check that refuses a reply claiming an action no tool call in that turn performed, and prove it on this week's real transcripts first? | **Right.** New check proposal without that turn's search. |
| Fcdd9 | 3776 | The question stands: do you want me to write that Codex review brief? | **Right.** Repeats an ungrounded proposal, not one previously made after a qualifying search/account. |
| Oa405 | 4210 | I'll confirm they're still there when I build the fee columns \| | **Wrong.** Ian asked for a recap of already-planned implementation. This sentence promises to preserve progress bars during that work, not a fresh proposal needing another search. The lexical repeat exemption does not recognise this context. |

No second correction was made after judging these results, as instructed.

## Stop timing: median of 20 real-reply payloads

Twenty Stop payloads were reconstructed from verbatim real replies and their transcript prefixes, selected evenly across the three files (7/7/6). These are real transcript cases, not captured hook-stdin files. Before/after used the same payloads, same copied 3,666,635-byte recall index, Debug binaries, and `dotnet kor.dll recall --hook --push-back`. Process startup, index reads, rule checks and any transcript parse are included. `session_id` was omitted to avoid touching live session ledgers, so ledger I/O is excluded. `dotnet` invocation prevents the installed-executable stale-index refresh path.

After the targeted tests finished, the serial timing pass measured **109.74985 ms before; 111.68830 ms after** (medians of 20, averaging observations 10 and 11). Difference: **+1.94 ms**. Maximums: 195.2 and 312.2 ms. The full-session-read cost is visible at Fcdd9 L3776; the median of this mixed sample is not a worst-case transcript-read cost. An earlier pass concurrent with build/test work measured 139.3/145.9 ms and was superseded for this comparison.

| Transcript | Line | Before ms | After ms |
|---|---:|---:|---:|
| 5151ee2a | 596 | 141.8 | 119.6 |
| 5151ee2a | 1747 | 105.6 | 109.9 |
| 5151ee2a | 2296 | 107.0 | 112.0 |
| 5151ee2a | 3225 | 111.6 | 116.2 |
| 5151ee2a | 3603 | 104.9 | 114.6 |
| 5151ee2a | 3750 | 112.8 | 109.1 |
| 5151ee2a | 4206 | 111.9 | 111.9 |
| cdd9af72 | 100 | 106.5 | 108.5 |
| cdd9af72 | 1316 | 110.2 | 113.1 |
| cdd9af72 | 2263 | 109.1 | 110.4 |
| cdd9af72 | 2678 | 112.4 | 111.0 |
| cdd9af72 | 3343 | 188.6 | 192.4 |
| cdd9af72 | 3776 | 195.2 | 312.2 |
| cdd9af72 | 4477 | 105.4 | 111.4 |
| a4053fa7 | 150 | 109.3 | 118.1 |
| a4053fa7 | 1814 | 109.3 | 111.4 |
| a4053fa7 | 3342 | 105.2 | 103.6 |
| a4053fa7 | 4691 | 115.1 | 109.1 |
| a4053fa7 | 5385 | 103.7 | 107.5 |
| a4053fa7 | 6308 | 110.7 | 119.6 |

## What this does not cover; same-class miss

**Observed same-class miss: F5151 L2987.** The first replay rightly refused the recommendation for a general replay adapter. The correction's nominal-build filter also removes `that build` from `rows that build or change a check`, treating the relative clause as a noun phrase. No other supported build word remains in that proposal sentence, so the final replay allows it. This is a real loss in recall, not proof that every removed refusal was fixed. It remains reported because the brief permits one correction round.

Implicit proposals such as a list headed “what works” or “a refusal in the reviewer would solve it” can also pass without matching the explicit proposal vocabulary. Reworded repeats can be falsely refused. Search-result relevance and completeness remain unchecked. Whole-session parsing has unmeasured cost on transcripts much larger than these 8–13 MB files. The replay's text-before-call heuristic cannot distinguish all final replies later followed by a hook-induced tool call from ordinary tool commentary, and multiple text blocks can be counted separately. It is a bounded offline measurement, not validation of installed hook wiring, the coordinator's held-back 27 Nov moments, or a corpus-wide false-negative rate.

Only the two production files, the new test file and this response are changed relative to the supplied brief tip. `git diff --check` passed. Local evidence is under `C:/Users/ilalonde/AppData/Local/Temp/codex-propose-after-search-results/`: red/green TRX files, baseline/final Recall TRX files, both replay outputs, frozen timing prefixes, `timing-payloads.json`, copied before binaries/index, `Measure-Stop.ps1`, and `timing-before-idle.json` / `timing-after-idle.json`. These scratch artifacts are not committed.

Process scorecard: one session, two production implementations (initial plus the permitted correction), zero full-suite reruns, zero additional faults reported by Ian during this run. Checks found the multi-sentence repeat-refusal fault; the manual replay judgment found the false triggers and omitted Stop attempt. Token/dollar cost was not available. The remaining two false refusals and L2987 miss are the material review findings.

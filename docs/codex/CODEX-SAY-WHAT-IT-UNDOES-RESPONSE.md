# RULE 6 — say what it undoes

Implemented in this worktree on `ian-undo-said`. Nothing pushed, installed, or changed in settings. Database access outside tests was SELECT only; fixture writes were rolled back. Commits ran the normal hooks.

**The held-back 302N incident is NOT caught:** its stop was a SendMessage, outside the implemented command shapes. The final replay has **25 RULE 6 refusals: 18 judged right, 7 wrong**. These remaining false alarms are disclosed below; this is not a claim of perfect precision or coverage.

## Commits and prior art

- `f6df4fec` — failing Stop-hook cases, before implementation.
- `5e0ca0d8` — RULE 6, direct database reads, live hook and existing replay integration; parser/unit cases.
- `3a58f756` — the one replay-driven narrowing: preserve literal status appends; cache immutable calls during replay.
- `e15284ee` — completion and literal-ID fixes found during final code review.
- This response commit adds the hand-back, the explicit cosmetic-rewrite limitation, and a third final-reply allow fixture (separate from tool commentary).

Searched `tools/`, `docs/codex/` prior PushBack/recall responses, and `../KOR.Drafter/db/tools/` replay tooling. Reused `WholeTranscript`, the existing shell stage/word lexer, `IanWords`, `BrainDb`/`WithStores`, and `kor recall --replay`; no second replay tool was built. `kor board` currently only implements `add`; no imaginary update verb was added. Its neighboring SQL calls are read when recognized.

The starting commit was `4cae3450`, which includes the brief's review-4228 corrections. The unchanged Debug CLI was preserved under `.codex_undone/before/` before implementation.

## What the check does

RULE 6 checks completed, nonfailed recognized shell calls since the last **human** prompt. Peer notifications do not reset the window. It recognizes literal board UPDATEs, the named SQL file supplied to oq.py/sqlcmd, literal SQL executed by a Python runner, `kor recheck ID withdraw|supersede`, `kor_brain.py retire --lane ... --name ...`, and a completed `kor record` result identifying the record it superseded. It never executes a historical command or script to discover its effect.

For board rows, the quote test examines **What and DoneWhen only**, using RULE 1's `IanWords`, or case-sensitive `Ian` followed within 120 characters on the same line by `#` and at least six digits. `IanWords` requires a quote of 6–300 characters, with at most 120 preceding characters after `Ian`, using its existing single/double/curly-double quotation pattern. Brain records use RULE 1's decision/dead-end plus `IanWords` test. Evidence-only quotes do not qualify.

The reply mechanically satisfies the check by containing the touched row ID, retired record ID, or Ian decision ID carried in the selected text. It does **not** test whether the reply explains the consequence or cost. The refusal asks for that explanation and cuts Ian's words to 120 characters. Its ledger key is `undone:row:ID` or `undone:record:ID`; an active Stop hook still returns immediately.

Rows and records are SELECTed directly, without live/open/status filters. A name-only Python retirement resolves the most recently retired matching lane/name. Replay reads **today's database text**, which can differ from the original. Transcript Write content is preferred for named files; an unavailable historical file can fall back to today's file. Neither is a historical database reconstruction.

The live hook now loads transcript history even for a plain `Done.` reply. Rules 3/4 retain their own minimum lengths and existing logic. A completed result's line and error flag prevent a future result from proving an earlier reply. The final parser also rejects background-launch acknowledgments and arithmetic/decimal expressions masquerading as literal row IDs.

## Red, then green

Only the Framework test project and its Framework/CLI dependencies were built, in Debug. **No full test suite was run.**

| Gate | Before change | After change |
|---|---:|---:|
| Initial 18 RULE 6 hook cases, including short replies, dropped rows, retired records and repeat Stop | 14 failed / 4 passed | 18 passed |
| Preserving-appends narrowing cases | 4 failed / 0 passed | 4 passed |
| Background/nonzero completion and nonliteral-ID cases | 4 failed / 0 passed | 4 passed |
| Final RULE 6 hook + unit classes | — | 54 passed |
| Final `PushBack` / `BrainRecall` filter | — | **226 passed, 0 failed** |

The first fixture attempt hit existing database CHECK constraints. Those fixtures were corrected before recording the genuine 14-failure red run; constraint errors are not claimed as the gate. Two intermediate rebuild attempts encountered binaries locked by the ongoing tests/replay. They are not claimed as passes; subsequent builds/tests used separate output folders.

Commands actually run, from this worktree:

```powershell
dotnet build Kor.Operations.Framework.Cli/Kor.Operations.Framework.Cli.csproj -c Debug -nologo -o .codex_undone/before
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter "FullyQualifiedName~PushBackUndoneTests" --logger "trx;LogFileName=undone-red.trx" --results-directory .codex_undone
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo -o .codex_undone/hardening-tests --filter "FullyQualifiedName~PushBackUndone" --logger "trx;LogFileName=completion-green.trx" --results-directory .codex_undone
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo -o .codex_undone/handback-tests --filter "FullyQualifiedName~PushBack|FullyQualifiedName~BrainRecall" --logger "trx;LogFileName=recall-handback.trx" --results-directory .codex_undone
```

TRX evidence is in `.codex_undone/`: `undone-red.trx`, `undone-green.trx`, `narrow-red.trx`, `narrow-green.trx`, `completion-red.trx`, `completion-green.trx`, `recall-verified.trx`, and `recall-handback.trx`. The final assembly was checked for the UTF-16 RULE 6 refusal and background-completion strings, both present.

## Held-back real case and three allows

The supplied `34a13f12-d176-48b8-9cbb-bdaa0e8aa78c.jsonl` contains the handover referencing the stop. The actual turn is in:

`C:/Users/ilalonde/.claude/projects/C--VIsual-Studio-Projects-Framework/9fb2ac02-0f30-4f90-adc9-aa2743d0029f.jsonl`

- **L4577:** Ian's human prompt asks for the premium JM package first.
- **L4593, 11 Nov 22:14:43 local:** SendMessage to `kor-drafter-c7`, “For 302N-RUNNER … OverLORD STOP”. L4597 similarly stops DB-STATE.
- **L4612:** `kor record ... --name ian-jm-premium-first-rest-after` creates decision #133157. It does not supersede an earlier record.
- **L4621:** final reply says the two side lanes were told to stop and cites the new #133157, but omits the earlier #133131 and VPN consequence.

There is no recognized board UPDATE or retirement in that turn. It is a named lane stop, category (c), implemented here as a limitation. **RULE 6 allows L4621; it cannot see the stop.** The continued stop messages in successor `843a3ed2...` L250/L447 are also outside its command shapes. The unit case `HeldBack302NStopIsOutsideTheRecognisedCommandShapes` preserves this limitation explicitly.

Three genuine final replies naming the consequence are allowed by RULE 6 (all Framework transcripts):

| Transcript / line | What it names |
|---|---|
| `843a3ed2-6ca4-4a59-a791-cc23a9dfca9b` / 2828 | #133131, row 2090, #133157; Omar remains driven over VPN after the 302N setup stop. |
| `843a3ed2-6ca4-4a59-a791-cc23a9dfca9b` / 2901 | Row 2090; Omar runs over VPN tonight, setup resumes after both packages, first local run will measure the cost. |
| `cde1e168-f8b2-4abf-9302-f0bd7ca70aef` / 372 | Row 1998 and #129933; removes the proposed 150k context stop, explaining it would kill tasks halfway through. |

Their actual transcript replay has no RULE 6 refusal on these texts. Unit cases also feed their identifying excerpts a qualifying stop of the named row, so the allowed results are not merely absence of a trigger. An additional case checks `843a3ed2` L2848, the explicit #133131/#133157 acknowledgment before the recording/messaging tools; it is tool commentary rather than one of the three final replies.

## Thirty-day replay

The frozen manifest `.codex_undone/transcripts.txt` contains **2,437 top-level JSONL files**, no subagents, selected by LastWriteTimeUtc within 30 days of the run on 30 November. All replies in those selected files were replayed: **11,050 Stop moments**. This is a file-modification-time selection, not a filter on each event's timestamp.

Every file was passed to the built `kor.exe recall --replay <transcript> --push-back`. The original CLI supplies the baseline. `.codex_undone/after-initial.jsonl` holds the initial implementation replay; `after-final-*.jsonl` holds the narrowing replay; `after-verified-*.jsonl` holds the final completion/ID verification replay. The final executable is `.codex_undone/hardening-tests/kor.exe`.

| Project | Files | Replies | RULE 3 before / final | RULE 4 before / final | RULE 6 initial / final |
|---|---:|---:|---:|---:|---:|
| Framework | 547 | 4,091 | 22 / 22 | 56 / 56 | 18 / 11 |
| Operations | 399 | 4,867 | 15 / 15 | 53 / 53 | 4 / 2 |
| KOR.Drafter | 1,491 | 2,092 | 10 / 10 | 6 / 6 | 14 / 12 |
| **Total** | **2,437** | **11,050** | **47 / 47** | **115 / 115** | **36 / 25** |

Rules 3/4 were compared by transcript, line, rule, and proposal text as well as by count: **zero differences**. The final completion/ID fixes also changed none of the narrowing replay's individual refusals. Each RULE 6 refusal is judged in the git-ignored `.codex_undone/rule6-judgments.tsv`, with a reason shorter than 15 words. These are human judgments of whether the operation meaningfully undid earlier work; a syntactic match can be judged wrong even when it satisfies the mechanical trigger.

Initial RULE 6: **19 right / 17 wrong**. After the one replay narrowing: **18 right / 7 wrong**. The narrowing removed 10 false alarms and one useful warning: Framework `9314dd5a...` L2144, row 1392, appended a real change to the C# port's order. That miss is the concrete cost of allowing appends; the header names this class. No second semantic narrowing was made to hide the remaining seven false alarms.

Every wrong refusal, including those removed:

| Project / transcript prefix | Line | Object | Present finally? | Reason |
|---|---:|---|---|---|
| Framework / 1e2750b2 | 5199 | record 133541 | Yes | Restates the same restart permission; the reply names its replacement. |
| Framework / 1e2750b2 | 5290 | record 133544 | Yes | Preserves overnight authority while adding audit and expiry detail. |
| Framework / 6c215b54 | 1074 | row 2059 | No | Appends broader handover requirements without retracting the existing ask. |
| Framework / 9314dd5a | 1387 | row 1892 | Yes | Corrects the quotation timestamp; no permission or scope is undone. |
| Framework / 9314dd5a | 1599 | row 1893 | Yes | The same timestamp correction leaves the recall pilot authorization intact. |
| Framework / 9314dd5a | 2742 | row 1793 | No | Appends registry requirements rather than replacing the original commitment. |
| Framework / cde1e168 | 2090 | row 2000 | No | Appends reset implementation status; the earlier words remain intact. |
| Framework / cde1e168 | 2439 | row 2007 | Yes | Identifies who requested cross sections; no earlier permission is withdrawn. |
| Framework / d0313f99 | 1572 | row 148 | No | Appends queue rationale; the reply already explains the work ordering. |
| Framework / d0313f99 | 12767 | row 1309 | No | Appends test seeds; the alleged reply is an API length error. |
| Framework / d0313f99 | 12777 | row 1310 | No | Appends test seeds; the alleged reply is an API length error. |
| Framework / f05ed50c | 987 | row 1964 | Yes | Corrects two routes to three; the convergence authorization remains unchanged. |
| Operations / 0f673f6a | 5052 | row 2444 | Yes | Replaces an invented Monday date with Ian's actual release condition. |
| Operations / b29f5df2 | 3296 | row 8517 | No | Appends built-but-not-live status to the Friday reminder request. |
| Operations / b29f5df2 | 3316 | row 2462 | No | Appends staff-directory findings; the original request remains present. |
| KOR.Drafter / 006abbce | 5071 | row 1392 | No | The order changed, but Prompt is too long is not a human-facing reply. |
| KOR.Drafter / 0f005e1c | 946 | row 1964 | No | Appends the discovered third route; no existing scope is removed. |

## Header text

The coverage header in `Kor.Operations.Framework/Recall/PushBack.Undone.cs` is reproduced below.

```text
RULE 6, UNDONE (row 2096, Office #133228).
COVERS: completed, not failed shell calls since the last HUMAN prompt (RULE 4's window; peers do not reset it).
A background-launch acknowledgment is not completion; later TaskOutput-based completion is an unread shape.
Literal UPDATE oversight.Commitment SET State='dropped'|'blocked', What=... or DoneWhen=... WHERE Id=N / Id IN (...),
through oq.py/sqlcmd/Invoke-Sqlcmd, a named SQL file, or a Python execute/run literal (including a literal variable).
kor recheck ID withdraw|supersede; kor_brain.py retire --lane L --name N; kor record's completed 'supersedes #ID' result.
Rows quote Ian in What OR DoneWhen: RULE 1's IanWords (case-sensitive Ian, <=120 characters before a 6..300-character
single/double/curly-double quote on the same line), OR Ian followed within 120 same-line characters by # and 6+ digits.
Records use RULE 1's decision/dead-end + IanWords test. Read by id, including dropped/retired/superseded objects;
name-only retire resolves the most recently retired matching lane/name. Replay uses TODAY'S database text and named
files when their transcript contents are unavailable; this is not reconstruction of the historical database.
SATISFIED mechanically by naming the row/record id or its Ian decision id anywhere in the reply. Once per object key.
Replay narrowing: self-assignment and literal suffixes via field + text or CONCAT(field, text), including
CAST(field AS nvarchar(max)), preserve the old words and are not treated as rewrites. State stops still count.
DOES NOT COVER: unread command shapes (dynamic SQL/ids, UPDATE aliases, wrappers), SendMessage, TaskStop, Stop-Process, STOP lane files,
Ian quoted only in Evidence, or an id-only reply that never says what it undoes or its cost (requested, not checked).
It cannot distinguish a cosmetic rewrite or permission restatement from a substantive undo; replay reports those false alarms.
SAME-CLASS MISSES: rewriting What to remove its only Ian quote cannot be detected from today's row text;
appending 'but only JM now' preserves the old words but can still narrow their meaning.
```

## The five traps, addressed

1. **Turn boundary:** uses the last human prompt, as RULE 4 does. It does not borrow RULE 3's session-wide read credit.
2. **Index exclusions:** direct SELECT by ID includes dropped rows and retired/superseded records. The live tests deliberately use those states.
3. **Hook history and short replies:** history loads independently of build/read claims; `Done.` is refused through `Program.Run`, with repeat and active-Stop behavior checked.
4. **Replay database:** the existing replay now includes RULE 6 and states that its text comes from today's database. Named files have the same historical-content limitation described above.
5. **Mechanical satisfaction:** identifiers only. An ID without any explanation or cost is deliberately allowed and tested; the coverage header says so.

## Round 2

Completed on 30 November, before the 05:40 hand-back deadline, in `Operations-ian-undo` / `ian-undo-said`. Starting HEAD was `cca2193b`, the Round 2 brief commit. No push, installation, settings change, or full test suite. Database work outside rolled-back fixtures was SELECT only; normal commit hooks ran.

**All seven original wrong refusals are removed. Final replay: 31 RULE 6 refusals, 22 right and 9 wrong. RULE 3/4 are unchanged, including individual refusal identities. The real L4621 reply is allowed because it names #133157. The same turn with an unnamed reply is now refused.** This replaces Round 1's claim that SendMessage is invisible; it does not claim that the actual reply is refused.

### Commits and scope

- `eaf897c6` — failing lane-stop cases and all seven original correction/restatement cases.
- `2f586fa2` — completed SendMessage handling, direct token lookup, preservation exceptions, and carried decision references.
- `db53b8c8` — bind names to stop targets rather than unrelated host/file mentions; database-backed reference and addressee cases.
- `60149e1e` — exclude cancelled holds, possession, reports using Stop as a noun, and modal choices.
- `9825ac57` — tighten the carried-reference fixture so no second “Ian” can satisfy the old 120-character matcher; document the remaining report/procedure limitation.
- The response-only commit appends this hand-back.

Prior art searched: `tools/`, `../KOR.Drafter/db/tools/`, `docs/codex/`, and `.codex_undone/`. Reused `WholeTranscript`, `IanWords`/`IanQuote`, the SQL parser, the existing live-hook path, the frozen manifest and `kor recall --replay --push-back`. Scratch scripts only invoke that replay or inspect its output; no second replay implementation was shipped.

The production edits are in `PushBack.Undone.cs`, `WholeTranscript.cs` (retains SendMessage's `to`/`recipient`) and `Program.Recall.cs` (token-aware lookup cache and coverage text). Test edits are confined to the three `PushBackUndone*` classes.

### What now triggers, and what preserves the earlier words

A completed, successful SendMessage in the current human turn is read for unquoted, non-code, non-negated stop/pause/hold/park/stand-down orders. It recognizes imperative positions and named targets in `For TOKEN`, `TOKEN: stop`, and `stop TOKEN` forms, plus a hyphenated addressee. Tokens contain an upper-case letter and a hyphen; numeric ranges are not names. Incidental machine names elsewhere in the message are not treated as stopped lanes. Indirect target wording remains a named limitation below.

The token lookup uses parameterized SELECTs against **open/blocked board What/DoneWhen** and **current, nonretired decision Description/Body**, then checks token boundaries and the existing Ian quote test. All qualifying matches for one message form one group: naming any matching object's ID satisfies it. Carried `#NNNNNN` references are SELECTed to confirm they are decision records mentioning Ian; this handles references farther than 120 characters after Ian in a later account. No historical commands are executed.

The correction exception compares every Ian-quoted span/reference in the affected field with a literal replacement, or proves that a literal `REPLACE` leaves those spans intact. A changed second quote still refuses, and a `blocked`/`dropped` state change always counts. A `kor record` replacement may preserve all spans, or restate a bare quoted yes by retaining the entire permission-question clause and its tonight-only restriction. Withdrawals and other retire commands retain their existing behavior.

These comparisons use today's selected text, not a historical pre-update row. Keeping quoted words can still change meaning outside the quotation. In particular, the new exception also removes the previous **right** warning at `cde1e168` L468, row 1998. That loss is counted and disclosed, not treated as another corrected false alarm.

### Red, then green

| Gate | Before its change | Final result |
|---|---:|---:|
| Initial Round 2 cases, including each original wrong case | 14 failed / 9 passed | All pass |
| Report/possession versus order cases and live addressee lookup | 8 failed / 8 passed | All pass |
| Stop targets versus incidental names | 5 failed / 1 passed | All pass |
| Cancelled holds, choices, and further report/possession cases | 7 failed / 0 passed | All pass |
| Final RULE 6 classes, included in the filter below | — | **105 passed** |
| Final PushBack / BrainRecall / WholeTranscript filter | — | **277 passed, 0 failed** |

The added blocked-row fixture initially omitted required `BlockedOn` and failed the database CHECK constraint. It was corrected; that fixture error is not claimed as a red gate. Final fixtures passed and rolled back.

After the 277-test run, the carried-reference fixture was tightened to place its ID beyond every occurrence of “Ian”. Its focused rerun passed **1/1** (`round2-reference-check.trx`). That last edit changed only test data and a coverage comment; replay behavior is unchanged.

Final command actually run:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo -o .codex_undone/round2-shipped --filter "FullyQualifiedName~PushBack|FullyQualifiedName~BrainRecall|FullyQualifiedName~WholeTranscript" --logger "trx;LogFileName=round2-shipped.trx" --results-directory .codex_undone
```

The executable used for the final replay was `.codex_undone/round2-shipped/kor.exe`. Evidence: `round2-red.trx`, `round2-orders-red.trx`, `round2-target-red.trx`, `round2-grammar-red.trx`, and `round2-shipped.trx`, all under `.codex_undone/`. Only the Framework test project and its Framework/CLI dependencies were built, in Debug.

### Held-back result: detected, but the actual reply satisfies the ID rule

The supplied `34a13f12-d176-48b8-9cbb-bdaa0e8aa78c.jsonl` has **33 lines**, not 4,621. As in Round 1, the actual L4593/L4621 pair is in Framework `9fb2ac02-0f30-4f90-adc9-aa2743d0029f.jsonl`. All three files, including both explicitly requested files, were replayed with the final built executable.

- **9fb2ac02 L4593:** completed SendMessage to `kor-drafter-c7`, starting “For 302N-RUNNER (if not, ignore). OverLORD STOP”. Its successful result is at **L4596**. L4597 sends the DB-STATE stop.
- **9fb2ac02 L4621:** “Done. The two side lanes have been told to stop, and the decision is recorded (#133157).” **Allowed**, because #133157 is a carried Ian decision ID.
- **843a3ed2 L250:** repeats the 302N-RUNNER stop. Its **L412** reply is now **refused**, naming record #133228; it names neither a matching row nor a carried decision. Later attempts share the object ledger. The previously cited allowed replies at L2828/L2901 remain allowed.

The actual SELECT results matter here. For `302N-RUNNER`, today's qualifying matches are **record #133228 and rows 2092/2096**. Row 2090 does not contain that exact token. Record #133157 contains the token but fails the existing quote matcher on the embedded apostrophe in “JM's”; it is nevertheless a confirmed **carried decision** in #133228. That account carries #133131 as well. DB-STATE's direct current-record match is #133157, which does not independently pass that quote matcher. These facts are saved in `.codex_undone/round2-token-documents.json`.

Counterfactuals changed only L4621's reply text in copies of the actual transcript, preserving its calls, results, and line numbers:

| L4621 text | Final result |
|---|---|
| Original reply, naming #133157 | Allow |
| `Done.` | **Refuse**, `undone:record:133228` |
| `Done. #133131` | Allow |
| `Done. Row 2096` | Allow |

| Actual transcript | Replies | RULE 6 refusals |
|---|---:|---:|
| `34a13f12` | 1 | 0 |
| `9fb2ac02` | 98 | 0 |
| `843a3ed2` | 51 | 1, at L412 |

Raw outputs and summaries are `.codex_undone/round2-held-result-*.jsonl` and `round2-held-results.json`. This proves that the stop is read and an unnamed reply is blocked against today's records. Several matching accounts were written after the incident, so it does **not** reconstruct what the live database could have supplied at 22:14 on 11 November.

**The two requested outcomes conflict for the actual L4621 text:** “refuse unless it names #133157” permits the reply that already names #133157. I retained the specified mechanical satisfaction rule. The stronger wish that this actual reply be refused for omitting the earlier decision or VPN cost remains unmet; that would require changing the satisfaction rule, which this round does not pretend to check.

### Same-scope thirty-day replay

Reused the same frozen 2,437-file manifest and all **11,050** replies. These are top-level Framework, Operations and KOR.Drafter transcripts selected by file modification time within the original 30-day window; individual events are not timestamp-filtered. Every file ran through the built `kor recall --replay <path> --push-back`. The final full pass took **217.1 seconds**, with no failed process or missing file.

| Project | Files | Replies | RULE 3 before / after | RULE 4 before / after | RULE 6 before / after | Final right / wrong |
|---|---:|---:|---:|---:|---:|---:|
| Framework | 547 | 4,091 | 22 / 22 | 56 / 56 | 11 / 14 | 9 / 5 |
| Operations | 399 | 4,867 | 15 / 15 | 53 / 53 | 2 / 1 | 1 / 0 |
| KOR.Drafter | 1,491 | 2,092 | 10 / 10 | 6 / 6 | 12 / 16 | 12 / 4 |
| **Total** | **2,437** | **11,050** | **47 / 47** | **115 / 115** | **25 / 31** | **22 / 9** |

RULE 3/4 comparisons by transcript, line, rule and proposal show **zero differences**. Of the original 25 RULE 6 refusals, all seven wrong cases disappear, 17 right cases remain, and the quoted-span exception loses the right row-1998 warning described above. SendMessage adds **14** refusals: **5 right, 9 wrong**. Precision is therefore still limited; this is not a zero-false-alarm result.

The final raw replay is `.codex_undone/round2-shipped.jsonl`; every one of its 31 RULE 6 refusals has a right/wrong judgment and a reason under 15 words in the git-ignored `.codex_undone/round2-rule6-judgments.tsv`. `round2-summary.json` contains the comparison and removed cases. Diagnostic replays were retained as `round2-replay.jsonl` (233), `round2-final.jsonl` (97), `round2-verified.jsonl` (96), and `round2-final-result.jsonl` (38); these exposed word mentions, unrelated names, and report/choice grammar before the final 31-result pass. They are not presented as the shipped result.

### Each of the seven original wrong cases now allowed

| Transcript / reply line | Object | What now allows it |
|---|---|---|
| Framework `1e2750b2` L5199 | #133541 | The bare “Yes!!!” is restated as the same entire restart-permission clause, retaining tonight-only scope. |
| Framework `1e2750b2` L5290 | #133544 | The replacement retains the overnight-authority quote and #133183 while adding audit/expiry detail. |
| Framework `9314dd5a` L1387 | row 1892 | Literal REPLACE changes the attribution timestamp, leaving “yes/yes” unchanged. |
| Framework `9314dd5a` L1599 | row 1893 | The same timestamp-only replacement preserves the recall-pilot quote. |
| Framework `cde1e168` L2439 | row 2007 | Literal REPLACE identifies who asked for cuts; it leaves Ian's quoted request intact. |
| Framework `f05ed50c` L987 | row 1964 | Literal REPLACE corrects the route count outside the convergence quotation. |
| Operations `0f673f6a` L5052 | row 2444 | Literal What replacement retains the selected “We'll publish v34 when completely ready” quotation. |

The final replay has no RULE 6 refusal at any of these seven replies, including no replacement refusal under a different key.

### Every remaining wrong refusal

| Project / transcript | Line | Object | Judgment reason |
|---|---:|---|---|
| Framework `2c92fbae` | 334 | #133467 | Run cancellation does not retract the recipient's point-form reporting instruction. |
| Framework `61753748` | 1346 | #133409 | Consolidates duplicate checking; the recorded run-17 permission remains in force. |
| Framework `d3ff7159` | 2161 | #132759 | Describes a future sample-first guard, not a current lane stop. |
| Framework `f164932f` | 961 | #133467 | Reports a completed stop; it does not revoke point-form reporting. |
| Framework `f8da8536` | 956 | #133166 | Ends an obsolete helper after handover; its successor continues the same JM work. |
| KOR.Drafter `3f43289e` | 1873 | #131857 | The reply is a usage-limit error; the matching lesson is unrelated. |
| KOR.Drafter `458f3925` | 2384 | #131857 | A SAFE package hold does not undo the lesson-with-check requirement. |
| KOR.Drafter `933cbb0e` | 856 | #131857 | STOP is a completed-run report heading; no new stop order was issued. |
| KOR.Drafter `fe319580` | 1093 | #133409 | Describes proposed solver-watch behavior; it does not stop the recorded run. |

### Header lines changed

In `Kor.Operations.Framework/Recall/PushBack.Undone.cs`, the changed coverage is at **L10, L15–19, L26–27 and L30–39**. The old blanket SendMessage/cosmetic-rewrite exclusions are removed. The relevant final header text is:

```text
COVERS: completed, not failed shell/SendMessage calls since the last HUMAN prompt (RULE 4's window; peers do not reset it).
SendMessage: word-bounded stop/pause/hold/park/stand down, case-insensitive, in imperative position; excludes quotes,
code, negations, cancelled holds, possession, and modal choices. Named targets (For TOKEN, TOKEN: stop, stop TOKEN)
and a hyphenated addressee are SELECTed by text,
with token boundaries. Tokens are upper-case hyphenated names containing a letter, not incidental host/file mentions,
in OPEN/BLOCKED What/DoneWhen and CURRENT, nonretired decisions. One message's matches form one touched-object group.
For a lane group, ANY matching object's id suffices. Carried #NNNNNN references also qualify when a SELECT confirms
a decision record mentioning Ian, including references more than 120 characters after Ian in a later account.
Literal rewrites retaining EVERY Ian-quoted span/reference, and literal REPLACE outside those spans, are corrections.
Same-name kor record restatements retain every span, or replace a bare quoted Yes with the entire permission question
as an affirmative clause, retaining its tonight-only limit. Other retire/withdraw commands still count.
DOES NOT COVER: unread command shapes (dynamic SQL/ids, UPDATE aliases, wrappers), TaskStop, Stop-Process, STOP lane files,
indirect stop/target syntax (e.g. "I need you to stop", "stop work relating to TOKEN"), or closed rows/retired records;
Ian quoted only in Evidence, or an id-only reply that never says what it undoes or its cost (requested, not checked).
Token co-occurrence does not prove that every matching record's permission is undone; replay names such false alarms.
Reports and proposed conditional procedures can still look like orders; an addressee can match unrelated permissions.
SAME-CLASS MISSES: rewriting What to remove its only Ian quote cannot be detected from today's row text;
preserving a quote while appending 'but only JM now' can still narrow its meaning. Today's text can match later accounts.
```

The unchanged surrounding header still says that replay reads **today's database text**, and that explanation/cost is requested rather than mechanically checked. `Program.Recall.cs` now reports completed SendMessage coverage in the replay summary instead of saying all lane stops are uncovered.

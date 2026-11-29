Round 6.2: one hole for a partial read of one stored record
========================================================

Implemented the single-record cut-read rule. **279 of 279 WholeGate tests pass** in Debug. All eight new cases fail on the unchanged 96001164 implementation; all 271 existing cases retain their passing verdicts. The real board close reconstructed in memory refuses with W3 naming the cut record, and passes after an uncut read of the same record.

**Cases and red/green proof.** Cases are in `Kor.Operations.Framework.Tests/WholeGateRound6CutTests.cs`:

| Case | Source line | Red on 96001164 | Green after |
|---|---:|---|---|
| Actual a4053fa7 record and reconstructed close | 36 | Required W3 absent | W3 names the one cut-record hole; matching uncut read permits close |
| Reply/SendMessage/Board/step, bare script path | 63 | Required W1 absent | W1/W3 apply; disclosure permits Reply, not close; uncut render discharges |
| Same, double-quoted script path | 63 | Required W1 absent | Same |
| Same, single-quoted script path | 63 | Required W1 absent | Same |
| Repeated cuts and later whole read | 82 | Expected hole absent | One open hole; repeated cut renews its window without duplication; whole read discharges; later cut can reopen |
| Other record/lane, denied or pending read, unsupported OPENED claim | 105 | Required W3 absent | None discharges the hole; matching completed uncut read does |
| Cut kinds, KeptWhole, listings and unnamed readers | 122 | Expected cut-record hole absent | Head/tail/character cuts create holes; proven-whole reads and listings do not |
| Record-specific accounting | 147 | Required W1 absent | Naming another record does not account; NOT OPENED naming this record accounts without discharging |

The actual fixture preserves L893's returned body and L960's Write content verbatim. Comparing the fixture strings against those two transcript entries returned true for both. The SQL callback supplies the Write content entirely in memory; the original SQL file was confirmed absent. The fixture uses L964's `oq.py -i` close against that path, without executing SQL. It checks exactly one hole with this key:

```text
record reference_weekly_deadlines_email_deltekdeadlinesync_2026_09_17 read cut (cut -c, head)
```

The quoted OUT OF SCOPE sentence and stored counts do not add findings. The uncut correction is constructed, not a claim that the original session performed it.

Only this project and filter were tested, in Debug:

```powershell
dotnet test "Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj" -c Debug --filter "FullyQualifiedName~WholeGate" -nologo
```

| Run | Passed | Failed | Total |
|---|---:|---:|---:|
| Existing cases on unchanged implementation | 271 | 0 | 271 |
| New cases added, implementation still unchanged | 271 | 8 | 279 |
| Final implementation | 279 | 0 | 279 |

TRX comparison by case name and outcome found exactly eight changes, all new cases, and zero changes among existing cases. `git diff --check` passed. No full suite or Release build was run.

**Implementation.** All production changes are in `Kor.Operations.Framework/Whole/WholeGate.cs`:

- Lines 928–969: identify a literal named `kor_brain.py show|render` invocation using the existing shell splitting/resolution, and describe its cuts using the existing cut patterns and KeptWhole exemption. Identity is the literal lane/name pair. No `kor` verb was added without evidence that it prints one named record's body.
- Line 1108: attach record identity to the hole. Line 1162: create one hole for a completed cut read, renew an existing open hole's call window on another cut, or discharge it on a matching uncut read. Pending and hook-denied calls do not earn a read. The rule uses the command's partial-look metadata rather than the record's prose.
- Line 1283: NOT OPENED / NOT CHECKED must name the record; generic words such as “record” and “head” cannot account for another record. A prose OPENED claim after an unrelated look cannot substitute for the matching reader. Existing non-record hole accounting remains unchanged.
- Lines 67 and 128: CHECKS / ALLOWS / DOES NOT CATCH comments.

Commits: `bcdeeaca` — `kor whole round 6.2 A: cases (codex)`; `c1e80290` — `kor whole round 6.2 B: track cut single-record reads until opened whole (codex)`. A was never amended. This response is committed last. Commits used an empty worktree-local hooks directory. Round 6's tests and response were retained unchanged.

**Replay, 96001164 → new implementation.** Both sides used the local Debug `kor.dll whole --replay`, with exact physical transcript prefixes copied into worktree scratch. No installation was performed. Representative invocation:

```powershell
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll whole --replay .codex-round6-2-scratch/a4053fa7-990.jsonl
```

| Transcript / physical prefix | Flags or holes old → new | Doors old → new | Refusals old → new | Every changed refusal line |
|---|---|---|---|---|
| d6f5fd54 / 261 | 2 → 2 | 2 → 2 | 1 → 1 | None; L261 Reply W1 remains |
| d6f5fd54 / 1108 | 2 → 2 | 9 → 9 | 0 → 0 | None |
| d6f5fd54 / 1112 | 2 → 2 | 9 → 9 | 0 → 0 | None |
| a4053fa7 / 892 | 0 → 3 | 8 → 8 | 0 → 1 | L890 Reply: allow → W1, for the three earlier cut records |
| a4053fa7 / 893, extra result-boundary check | 0 → 4 | 8 → 8 | 0 → 1 | L890 Reply: allow → W1, now including the deadlines record |
| a4053fa7 / 990 | 0 → 4 | 8 → 8 | 0 → 1 | L981 Reply: allow → W1, naming the four cut records |

These are separate prefix experiments, not additive session totals. Replay numbers its final Stop using the last semantic event, which explains L890 and L981 rather than the physical cutoff numbers.

The new a4053fa7 holes reported by replay are:

| Origin line | Record | Cut description |
|---|---|---|
| 558 | project_workload_meeting_round52 | head, cut -c |
| 581 | reference_oversight_schema_board_in_db | head, cut -c |
| 830 | reference_deltek_schema | cut -c |
| 890 | reference_weekly_deadlines_email_deltekdeadlinesync_2026_09_17 | cut -c, head |

The first three were exposed by the required replay; their source bodies were not additionally inspected outside the brief's named-line read bound. The L890 tool result is at physical L893 and contains 25 lines. The 892-line prefix therefore cannot contain this fourth hole. With L893 included, both the character cut and the head limit qualify under IsCut.

Plain replay still cannot see the a4053fa7 board closes because their SQL file is gone: the new plain-replay refusals above are Reply W1, not Board W3. The in-memory fixture is the required proof of Board W3 and its uncut correction. The CLI's file-loading behavior was not changed.

d6f5fd54 L1109 remains allowed: its result at L1112 has **17 lines**, fewer than `head -80`, with head as the final pipeline stage. KeptWhole therefore says this is uncut. Its stored 16-of-16 count remains stored prose; no new hole or count is added. The required L261 W1 refusal is unchanged.

Round 6's four `QuotedRecordReadersKeepStoredProvenance` cases also retain their verdicts. The two direct-output cases use `head -80` with two output lines and then perform an uncut read; they also omit `--name`. The two redirected cases contain no cut. None is a named cut read left without a later uncut correction, and none required an expectation change. No other existing case changed verdict.

Database evidence was restricted to `SELECT * FROM KorStandards.oversight.GuardRefusal WHERE Id IN (11713,11714,11715,11717,11740,11744,11745,11746,11747)` through `python -I tools/SqlQuery/oq.py -Q`. The four a4053fa7 rows are judged right, cite L890's stored OUT OF SCOPE sentence, and record W3 at Board. Row 11740 remains judged right; 11744–11747 remain judged wrong. No database write was made.

**Rule 11.** Cases compare cut versus uncut command metadata, head/tail limits versus printed line counts, character cuts even before a short head result, bare/single/double script paths, show versus render, literal record/lane identity, duplicate holes and window renewal, accounting versus discharge, denied/pending calls, and the W1/W3 door behavior. Stored counts and scope words remain non-measurements.

They do not prove the record body's truth or completeness independently of the command/output, interpret arbitrary shell wrappers, infer default lanes, resolve arbitrary computed names, establish content identity across reads, or independently establish successful retrieval from arbitrary non-hook error text. The unchanged IsCut logic remains command-wide; this is not a new pipeline provenance interpreter.

Same-class miss: a named record shortened by an unrecognized operation such as `awk 'NR <= 5'` can still look uncut. A partial Read of a saved file containing records also does not establish a named record identity for this rule. Neither was broadened in this job.

**Clock readings (UTC).** Start: 2026-11-29 00:58:21. End: 2026-11-29 01:10:42, read after implementation, tests, replay and response preparation, before the final response commit. TEMP/TMP were unchanged. No push, install, external edit, other guard/settings/hook change, or live write was performed.

**Corrections to the brief.** Starting HEAD was 4225ce9d, a brief-only commit over 96001164; the implementation matched the requested base. The L890 result is L893, so the requested 892-line prefix excludes it. L974 is an `api-request-blob`, not a separate assistant tool-use event as consumed by WholeTranscript; it does not independently create a replay door. The claim that no prior WholeGate case has a record reader piped to head is too broad: round 6 already has such constructed commands, but they are unnamed and KeptWhole. The coordinator's held-back-session verdicts, Release-build result, and documentation-search counts were not independently checked beyond the allowed evidence.

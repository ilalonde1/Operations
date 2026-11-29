Round 6: quoted record readers and board SELECTs
=============================================

Implemented the two faults in `WholeGate.cs`. Final gate tests: **271 of 271 passed** in Debug. No existing case changed verdict. The named wrong refusal disappears in replay; GuardRefusal 11740 still refuses at the original Stop moment.

**Fault 1 — stored record provenance.** `Kor.Operations.Framework/Whole/WholeGate.cs:361` accepts either closing quote for `kor`/`kor.exe` and `kor_brain.py`. `guard_log.py` and `board_render.py` already matched quoted paths, so those alternatives were retained. The existing redirected-output provenance machinery then correctly classifies the later file read without another implementation change.

`QuotedRecordReadersKeepStoredProvenance`, in `Kor.Operations.Framework.Tests/WholeGateRound6Tests.cs:33`, has these four cases:

| Quote | Output route | Unchanged 73be387e | Fixed |
|---|---|---|---|
| Double | Direct, cut, then read again | FAIL: stored text creates flags | PASS |
| Single | Direct, cut, then read again | FAIL: stored text creates flags | PASS |
| Double | Redirect, then `cat` | FAIL: stored text creates flags | PASS |
| Single | Redirect, then `cat` | FAIL: stored text creates flags | PASS |

Each case also checks bare paths and the named reader alternatives: recall, memory, start, read, events, checks, start-docs, kor_brain show/render, guard_log, and board_render. The text contains both the historical “16 of 16 ... wrong” count and an OUT OF SCOPE sentence. A real checker printing that text still produces W1. These are four parameterized cases with multiple assertions; not every assertion independently failed before the fix.

**Fault 2 — SELECT mistaken for a board write.** `WholeGate.cs:964` defines the bounded read recognizer; `WholeGate.cs:1021` subtracts that exception from the original board condition. The original requirement for a table mention plus UPDATE/INSERT remains. Every table mention must be recognized in SELECT/FROM context, and other SQL operation words prevent the exception. Literal `sys.path.insert(0, path)` supplies no SQL write. Unknown table-use syntax stays a Board door. The close expression is unchanged and only applies to a board command after this classification.

`PathSetupCannotTurnOnlyBoardSelectsIntoWrites`, at `WholeGateRound6Tests.cs:77`, supplies eight cases:

| Carrier | Predicate variants (two cases per row) | Unchanged 73be387e | Fixed |
|---|---|---|---|
| Python inline | Id list; `State = 'done'` | Both FAIL: Board instead of None | Both PASS |
| Python heredoc | Id list; `State = 'done'` | Both FAIL: Board instead of None | Both PASS |
| `oq.py -i` file | Id list; `State = 'done'` | Both FAIL: Board instead of None | Both PASS |
| Two SELECTs | Id list; `State = 'done'` | Both FAIL: Board instead of None | Both PASS |

Cases exercise Bash and PowerShell classification, with an unresolved real flag already in the ledger. Their write controls include UPDATE, INSERT, MERGE/WHEN MATCHED THEN UPDATE, alias UPDATE, DELETE with the import's INSERT word, EXEC, unknown statement syntax, SELECT INTO, and a CTE DELETE. They check each write alone, after a SELECT, and before a SELECT. Existing closes still receive W3; board writes still receive W1. Bare DELETE remains outside the original door boundary.

The exception is deliberately conservative, not a SQL interpreter. Quoted write vocabulary, unsupported projections, or other uncertain forms can still be treated as writes. This follows the brief's “If you cannot tell, it is a write” constraint rather than extending the change to general SQL parsing. CHECKS / ALLOWS / DOES NOT CATCH are recorded at `WholeGate.cs:63` and `WholeGate.cs:120`.

**Test proof and commits.** Only the Framework project's WholeGate tests were run:

```powershell
dotnet test "Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj" -c Debug --filter "FullyQualifiedName~WholeGate" -nologo
```

| Run | Passed | Failed | Total |
|---|---:|---:|---:|
| Original tests, unchanged source | 259 | 0 | 259 |
| Final new cases, source restored from 73be387e | 259 | 12 | 271 |
| Final implementation | 271 | 0 | 271 |

The red and green runs also wrote TRX results in the worktree scratch directory. Comparing result names and outcomes gives exactly 12 changes, all in WholeGateRound6Tests; **zero existing case changes**. Thus rounds 1–5's existing refusal assertions remain passing. `git diff --check` passed.

- `5ae78abc` — `kor whole round 6 A: cases (codex)`, tests alone.
- `79c22fdc` — separate A2 correction to shell quoting in four new close controls. Their initial quoting escaped the SQL state quotes, which the existing close recognizer does not recognize. That was a fixture error, not one of this task's faults. A was never amended. After correction, all twelve cases were rerun against unchanged 73be387e source and each failed at its intended assertion: four at the stored-flags assertion and eight at Board-versus-None.
- `af28b297` — `kor whole round 6 B: preserve quoted readers and exclude bounded board SELECTs (codex)`, implementation and rule comment only.

This response is committed last. Commits used an empty worktree-local hooks directory. No push, installation, live write, full-suite test, or edit outside the worktree was performed; TEMP/TMP were not changed.

**Replay.** Both versions used the locally built Debug CLI, not the installed kor. Inputs were exact physical prefixes of `d6f5fd54-d1f4-4657-9df3-6a10a66f615a.jsonl`, copied into worktree scratch. The old source matches 73be387e; the final source is af28b297.

```powershell
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll whole --replay .codex-round6-scratch/d6f5fd54-261.jsonl
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll whole --replay .codex-round6-scratch/d6f5fd54-1108.jsonl
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll whole --replay .codex-round6-scratch/d6f5fd54-1112.jsonl
```

| Physical prefix | Flags/holes old → new | Door moments old → new | Refusals old → new | Changed refusal lines |
|---|---|---|---|---|
| Through 261 | 2 → 2 | 2 → 2 | 1 → 1 | None; L261 Reply W1 remains |
| Through 1108 | 2 → 2 | 9 → 9 | 0 → 0 | None |
| Through 1112 | 3 → 2 | 9 → 9 | 1 → 0 | L1109 Reply W1 → allow |

These are independent prefix experiments, not an additive whole-session total. The 1112 prefix includes the result of the L1109 call; replay prints its last semantic event's line, L1109. That is the only changed refusal line in these replays. Its key was `tools/claude_look_guard_test.py` followed by the historical 16-of-16 sentence. The retained L261 refusal names the L237 populations `jun exact match 40 within 2 78 of 98` and `app exact match 8 within 2 44 of 98`. This reproduces the required judged-right refusal at its Stop boundary.

Database evidence was limited to this SELECT through the required helper:

```powershell
python -I tools/SqlQuery/oq.py -Q "SELECT * FROM KorStandards.oversight.GuardRefusal WHERE Id IN (11740,11744,11745,11746,11747)"
```

All five rows name d6f5fd54. Row 11740 is judged right and cites L237 at Reply; 11744–11747 are judged wrong and each names the L1109 stored record count at Board. The inspected L1109 command and L1112 result corroborate that origin. Fault 2 uses constructed evidence, as requested; no held-back moment was sought.

**Rule 11.**

| Fault | Compared properties | Not established | Same-class miss retained |
|---|---|---|---|
| Record reader | Bare/single/double path spelling; named scripts/verbs; cut/direct/repeated reads; redirected file provenance; stored count and hole versus real checker output | That stored claims are true; arbitrary wrappers; overwritten files outside transcript-visible provenance; mixed command semantics | An unknown wrapper printing stored GuardRefusal prose through a variable table name can still look like a fresh check. |
| Board read | SELECT versus existing writes; done predicate versus close; inline/heredoc/file carriers; two SELECTs and mixed batches; aliases, MERGE, and uncertain table-use syntax | Full SQL/shell semantics; arbitrary computed SQL; all projection, comment, or quoting grammars; SQL executed inside an unseen script | Bare `DELETE FROM oversight.Commitment ...` has neither UPDATE nor INSERT and still is not a Board door. A board write hidden in a Python wrapper remains outside this fix. |

The stored 16-of-16 sentence brushes against the excluded number misparse; its arithmetic parser was not changed. The DELETE and script-wrapper misses above likewise remain. No other excluded fault was repaired.

**Clock readings (UTC).** Start: 2026-11-29 00:33:21. End: 2026-11-29 00:45:38, read after implementation, tests, replay, and response preparation and before the final response commit.

**Corrections to the brief.** The starting HEAD was a3adace4, three brief-only commits after 73be387e, not literally 73be387e; the permitted source/test files matched that base. The parenthetical identifying 11744–11747 as “fault 2” is wrong: the rows and transcript tie them to fault 1. The given first-1108/first-1112 replay counts were reproduced. The claims about three sessions, 14 refusals, the helper's eight-of-fourteen attribution, and the author's documentation search were not independently established within the specified read bound.

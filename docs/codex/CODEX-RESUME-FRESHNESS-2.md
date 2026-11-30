# CODEX-RESUME-FRESHNESS-2 - round 2: replay recognises a save by kor state's own result line

Worktree: `C:\VIsual Studio Projects\Operations-resume-freshness`, branch `resume-freshness`, on top of your round-1
commits (e3a0e001, 69df2d30, 81ef2a91). Same limits as CODEX-RESUME-FRESHNESS.md: work only here, no push, no install,
no settings or hooks, no database writes beyond the tests' own rolled-back ones. This is the ONE fix round. About 15
minutes. Do NOT run the full Kor.Operations.Framework.Tests suite or kor testdiff (two suites at once collide in the
live database; the coordinator runs it alone afterwards) - run only the classes named below.

## What the coordinator's check found
The LIVE path met every point (a save is a row of this session in brain.LaneState, read on Check's connection). The
fault is in the REPLAY only: on a real session an asking Stop 4 seconds after a successful save carried
`resume_stale:true`. The save had been run as `K="C:/KOR-Operations/kor/kor.exe" && "$K" state --module ... --file ...`
and its result was `brain.LaneState <id>: <Module>, <n> characters, session <session id>`. Replay recognises a save by
the `ResumeCommand` regex on the COMMAND (TurnCapture.cs about line 671), which needs a literal `kor` token, so it
missed it. With the literal path substituted the same turn replays `resume_stale:false`. No test covers a save run
through a variable or wrapper.

## The change
1. First bring the branch up to date: `git merge origin/develop` (develop is 3bc87583 and now holds the context-warning
   job, which solved this same problem for the context hook).
2. In replay, a save is recognised by its RESULT, never by the command text: a tool_result that is not an error and
   holds kor state's own output line for THIS session id, whole line, CRLF accepted, a `--test` save not counted.
   That detector already exists on develop in `Kor.Operations.Framework/Context/ContextTranscript.cs` (the round-2
   result-line regex and its success test). REUSE it - move it to a shared place if replay cannot reach it; do not
   write a second regex. `ResumeCommand` is no longer what decides a save in replay; remove it if nothing else uses it.
3. The save's time stays the tool_result's transcript timestamp. Nothing in the LIVE path changes: `SessionCapture.Check`
   and `BrainStore.ResumeAge` are untouched.
4. `AtFirstStop()` now sets `EndLine = at - 1` (TurnCapture.cs about line 111), which changed replay's `end` field for
   existing turns against the installed kor. Say in the response why, and prove no existing consumer of `EndLine`
   changes behaviour - or put it back.

## Cases first (commit A2, red on 81ef2a91 after the merge), then the change (B2), then the response (C2)
In ResumeFreshnessTests' style, replay cases as transcript-line sequences: (a) a save through a shell variable with
the real result line -> the next asking Stop is NOT stale; (b) a command that says `kor state` whose result lacks the
line (a grep quoting the words) -> still stale; (c) the result line with ANOTHER session's id -> still stale; (d) an
error result holding the line -> still stale; (e) a `--test` save -> still stale; (f) a CRLF result -> not stale;
(g) a save, then an asking Stop 16 minutes later by the transcript clock -> stale again, 14 minutes -> not.
Round 1's 27 cases stay green; list any you had to change and why. Run `ResumeFreshnessTests`, `CaptureTests`,
`TurnCaptureTests` and `ContextTests` (the detector's own).

## Hand-back
Append a "Round 2" section to docs/codex/CODEX-RESUME-FRESHNESS-RESPONSE.md: commits, each case red-then-green, the
four classes' counts, the EndLine answer, and what replay still would not catch.

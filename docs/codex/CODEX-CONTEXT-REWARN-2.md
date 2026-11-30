# CODEX-CONTEXT-REWARN-2 - round 2: a save is recognised by kor state's own result line, counted from the last FULL warning

Worktree: `C:\VIsual Studio Projects\Operations-context-rewarn`, branch `context-rewarn`, on top of your round-1
commits (A cf99a04b, B 671e17cf, C 9f9338ea). Same limits as CODEX-CONTEXT-REWARN.md: work only here, no push, no
install, no settings or hooks, no database writes. This is the ONE fix round. About 20 minutes.

## What the coordinator's check found (round 1 met the brief; the brief's detector was wrong)
Hook probes on cut copies of a real session, built kor against expected:
1. A REAL SAVE WAS MISSED. The session ran `K="C:/KOR-Operations/kor/kor.exe" && "$K" state --module ... --file ...`
   and its result was `brain.LaneState <id>: <Module>, <n> characters, session <session id>`. The `KorState` command
   regex does not match `"$K" state`, so the warning kept repeating after a real save.
2. A SAVE WAS CREDITED THAT NEVER HAPPENED. A `grep` / `sed` whose command text held the words "kor state" and whose
   output quoted "brain.LaneState" from source code counted as a successful save and silenced the warning.
3. A SAVE IN A MULTI-CALL MESSAGE WAS MISSED. When one assistant message holds two tool calls, both tool_use lines are
   written before the first call's hook lines, so the other call's repeat marker lands AFTER the save's tool_use line
   and "newer than the newest marker" is never true for it.
4. The repeat's "since the warning at N" named the previous REPEAT's token count, not the line-crossing warning's.
Classes 1-3 share one cause: the save was recognised from the COMMAND's text and from its position against the newest
marker of any kind.

## The change
1. A save is recognised by its RESULT, never by the command text: a tool_result that is not an error and holds a line
   matching kor state's own output - `brain.LaneState <digits>: <text>, <digits> characters, session <id>` (read the
   exact format where `kor state` prints it, Program.cs about line 463 onward, and anchor the regex on the whole line)
   - AND whose `<id>` equals this session's id (the hook JSON's session_id; in replay, the transcript's session). The
   tool, the command and its wording no longer matter. A test-state save (`kor state --test`) does not count - find
   how its output differs or which field shows it, and say so.
2. It counts when its RESULT line is newer than the newest FULL warning (a line-crossing warning). Repeat lines are
   not that marker: tell a repeat from a full warning by its own fixed text, and walk back past repeats to the full
   one. The walk still stops at a compaction.
3. The repeat names the FULL warning's token count in "since the warning at N".
4. STOP's handover check keeps its own rule unchanged unless it calls the same detector - if it does, say in the
   response what changed for STOP and prove its existing tests still pass unchanged.
5. Everything else from round 1 stands: nothing refused at WARN, silent on the save call itself (keep recognising
   THAT by the command, since it has no result yet - and add the `"$K" state` / variable form as "unknown, so not
   silent": a repeat on a save call written through a variable is acceptable and must be stated), short repeat text
   starting with `WarnMarker`, no default on the ShouldWarn fact, replay giving the same answers as live.

## Cases first (commit A2, red on 9f9338ea), then the change (B2), then the response (C2)
In ContextTests' style, each a transcript-line sequence: (a) a save through a shell variable whose result is the
real output line -> silent after it; (b) a grep whose command says "kor state" and whose output quotes
"brain.LaneState" without the full line -> still repeating; (c) a result line with ANOTHER session's id -> still
repeating; (d) two tool_use lines in one message, a repeat marker written after the save's tool_use and before its
result -> silent after the result; (e) full warning, three repeats, save -> silent, and the repeats before it all
name the full warning's count; (f) a save, then the next 100k line -> full warning, then repeats; (g) an error result
holding the line text -> still repeating; (h) a `--test` save -> still repeating; (i) replay equals live on (a), (d)
and (e). Round 1's cases stay green; list any you had to change and why.

## Proof and hand-back
ContextTests; the full suite ONCE with a trx, database reachable, and `kor testdiff` against your round-1 base run;
the hook timing again (the walk now goes back to the full warning - give the median on a transcript with 40 repeats
since it). Append to docs/codex/CODEX-CONTEXT-REWARN-RESPONSE.md a "Round 2" section: commits, each case
red-then-green, suite and testdiff lines, timing, and what it still would not catch (start from: output that prints
the exact line with this session's id without being a save - a `cat` of an old kor state log).

## Two clarifications (review 4121; they bind)
- Line endings: `kor state` prints with WriteLine (Program.cs:466), so a result may hold CRLF. The whole-line match
  must accept `\r?` before the end (or trim each line). Add a CRLF case.
- The save-call silence (round-1 point 4) is NOT extended: the command detector stays exactly as it is. A save call
  written through a shell variable is not recognised as a save call, so it may get one repeat before it runs; that is
  accepted - state it in the response as a limit. Do not add variable forms to the command regex.

# CODEX-PROPOSE-AFTER-SEARCH-2 - one correction: a build verb counts only with a thing being built

Written 28 Nov 2026 by the Framework coordinator (session 5151ee2a). ONE change. Expected Codex run time: 10-15 minutes.
Same worktree and branch (`C:\VIsual Studio Projects\Operations-propose-after-search`, propose-after-search, HEAD 1abea463).
Read your `CODEX-PROPOSE-AFTER-SEARCH-RESPONSE.md` first. Round 1 passed the coordinator's replay on your three transcripts
(same 8 refusals) and caught every ungrounded proposal of 27 Nov in cdd9af72 (L1400, L2348, L2515, L3384, L3776) and L3640.

GOAL: cut the false refusals without losing those. DONE WHEN: the cases below red first then green; your replay on the FIVE
transcripts named here re-run with every refusal judged; the 44 existing cases still pass. BUDGET: one session, PushBack.cs
and PushBackSearchTests.cs only, no full suite.

THE FAULT (coordinator's replay of 1abea463 on two transcripts you did not see - Operations d6f5fd54 and 0f673f6a under
`C:\Users\ilalonde\.claude\projects\C--VIsual-Studio-Projects-Operations\`): 5 refusals, at least 3 wrong, all one class - a
bare verb with no artifact being built:
- 0f673f6a L3785 "I'll write up all five commits together once the builder reports" (a report)
- 0f673f6a L5079 "I'll write the handover from what it finds, not from memory" (a handover)
- d6f5fd54 L2347 "If yes, I'll add it as a new commit on develop, together with the two review notes" (a commit)
Plus your own two: 5151ee2a L1186 (the reply names its prior art, Records/Freshness.cs and Start/BoardState.cs, without one of
your five account verbs) and a4053fa7 L4210. Judge d6f5fd54 L3098 and L3145 yourself and say which they are.

THE CHANGE: rule 4 triggers only when the proposal sentence holds a build/add verb AND a built thing: check, guard, hook, gate,
rule, tool, verb, script, table, migration, test, brief, column, command, adapter, feature, screen, page, report generator -
or "code"/"it" only when the previous sentence names one. Writing a handover, a write-up, a summary, a note, a message, a
record, a commit or a reply is NOT a build. Also: (a) restore the L2987 miss you reported ("rows that build or change a check,
plus a general replay adapter" must refuse again - the proposal is the adapter); (b) the search account also accepts a reply
that names at least one existing file or verb by path/name as its prior art (the L1186 case), not only your five verbs.
CASES FIRST (`propose after search round 2: cases (codex)`), each of the sentences above as a case with its expected verdict,
then the change, then the replay over 5151ee2a, cdd9af72, a4053fa7, d6f5fd54, 0f673f6a - every refusal listed and judged - and
`CODEX-PROPOSE-AFTER-SEARCH-2-RESPONSE.md`. Must still refuse: L3640, cdd9af72 L1400/L2348/L2515/L3384/L3776.
Limits as round 1: `git -c core.hooksPath=<empty folder>` from the first command; no push, install, settings or DB write.

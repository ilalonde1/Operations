# How we build - the operating method (EDICT)

Ian, 31 Oct 2026: "The ability to develop efficiently is just as or more powerful than the applications that are built."
"I'm only ok cutting spend so far as it doesn't cut IQ." This is binding on every session, as CLAUDE.md rule 15 says.

Why it exists: Halifax v4 (30 Oct) shipped right but cost far too much - six sessions days old, every message relayed
through the lead, four full Revit reruns, hundreds of full-page renders, and side threads reported as news. Ian ran
out of a 20x weekly allowance plus $1,000 of credits. The output was good; the process was not.

## 1. The swarm stays; it runs lean

Five or six sessions, one module each, converging on one plan with a lead holding it, is the strength. Keep it.
What is fixed is how it runs:
- **The lead** holds the plan, approves, merges and LOOKS. It keeps its own context small: large reads go to a
  background helper that returns the answer, not the files.
- **Workers** own one module each. They report to the lead only at a DONE point or for a DECISION. No "noted", no
  "go ahead", no progress chatter. Status, evidence and blockers go on the oversight board (KorStandards
  `oversight.Commitment`), which every session reads; messages are for decisions and hand-offs.
- **The right model per role:** judgement, review, characterisation and the lead on the top model; mechanical work
  (migrations, censuses, long builds) may run on a smaller one.
- **Ian hears three things only:** a change to a deliverable, a decision that is his, an answer to what he asked.
  Internal work stays on the board.
- **Judgement moments get a fresh reader** (Ian 26 Dec #164099): telling Ian something is done, asking him a decision,
  closing a board row. A session not anchored on the work reads it first, as `kor plan-review` does for a plan; the
  rule is being built by extending kor plan-review to these moments.

## 2. Wisdom lives outside sessions, so sessions can be short

A session's memory fades by compaction anyway. Lessons that last are written where every session inherits them:
CLAUDE.md rules, memory files, hooks, code (checks, red tests, gates), KorStandards rulings, the board, and each
module's RESUME / handover note.
- A session runs for a deliverable or a working day, not per task and not for days. Compact when heavy; restart
  only at a clean point.
- **Before any restart, a real handover:** state, decisions, traps, and the lessons of the stretch - in the RESUME
  note and memory, not left to a compaction summary.
- **A fresh session proves itself before it works:** it answers five questions from the handover (where things
  stand, what is next, the traps, who owns what, what not to touch). A wrong answer fixes the note first.
- **A lesson becomes a rule, a hook or a check the same day.** A lesson only a session remembers is lost with it.

## 3. Catch faults before the expensive step

The costliest thing we do is a full Revit run. Order every change: checks on the read (seconds) -> offline replay
(minutes) -> only then Revit. Every fault found on a plot becomes a check that runs earlier next time. A check must
read what was BUILT (Revit's readback, the e2k), not only our own requests - the 30 Oct pad turn passed every check
that read only our requests.
- **A guard checks what a session DOES** - its commands, files, DB rows, diffs, test results - never the wording of a
  reply (Ian 26 Dec #164099). Part A of D9 judged 742 refusals (Framework lanes/2026-12-26/D9A-GATE-TABLE.md): the
  prose-matching gates were wrong 70 of 84 (promise), 10 of 12 (absence), 10 of 10 (kor-repeat); gates on concrete
  acts were wrong 0 of 92 (kor-no-new-python), 0 of 57 (kor start-docs), 14 of 198 (kor-context-read).

## 4. Understand before fixing

Two faults of one shape: stop, name the class in one sentence, write the check that finds every instance, then fix
once (CLAUDE.md rules 10 and 11). A measured cause before any code; if the measurement refutes the stated cause,
close it on the measurement and write no fix.
**Mend, in every project** (Ian #151012, #151584, office-wide #151652: "We edit like a human - iteration. We don't start over from scratch every time"; "you must first IDENTIFY the issue then identify the proper fix THEN MEND THAT"): say what is wrong, what the fix is and what stays untouched; kor plan-review sends back a brief that redoes the whole where a part is wrong.
**The loop, for one kind of mistake** (Ian 29 Dec 2026, "YES!!!" to making it permanent; the page is
`C:\VIsual Studio Projects\Framework\docs\THE-LOOP.md`): pick ONE kind of mistake; build the score, X of Y over several
jobs, before any change; fix the pass mark; set one job aside unopened; make one change at a time, kept or undone by the
score; Codex tries to break it before it goes in (the Framework lead starts Codex). kor plan-review sends back a helper's brief
without these parts, unless it says in one line why the loop does not fit.

**The hard-problem lane** (board row 2251; Ian 20 Nov: "TARGET tough problems ... codex targeted just at those hard but
focused problems"). The LEDGER is the dead-end records: each refuted experiment is `kor record --kind dead-end` with its
input sha (kor recall can show it to the next session; the kor repeat gate that refused repeating one was cut, D9 26 Dec). The TRIGGER is two of them: when a dead-end record makes two or more
current dead ends in the module on one subject (a shared name stem or board row, plus shared content words), the stall
guard names the problem HARD - a notice, not a refusal. The BRIEF is one `docs/codex/CODEX-HARD-<topic>.md` in the
repo with the evidence pack (the dead-end ids and their input shas), on the KOR.Drafter
`docs/codex/CODEX-HARD-SAFE-DUPLICATE-MESH.md` pattern: one model, one question, ranked candidates, the cheapest
discriminating run. Every finding from it becomes a brain record, a check or a KorStandards ruling - never only an .md.

## 5. Every piece of work starts with three lines

Goal; done-when; budget (time, runs, and what it may read). One owner. A finish line written before the work.
**Done means a pointer a machine checks** (Ian 26 Dec #164099): a sha, a row read back, a test's output - not a
sentence saying it is done. The proof-to-close work of 27-28 Nov (#140399, #141193) is the base.

## 6. The scorecard - measure the process, not only the product

For every deliverable, recorded on the board when it ships:
- cost (tokens / dollars), sessions used, session age at the end;
- full reruns of the expensive step;
- faults caught by a check vs caught by Ian or an engineer (target: zero that a check could have caught);
- messages per decision.
Driven down deliverable over deliverable.

## 7. Ten minutes after each deliverable

What cost most; what slipped past the checks; one change to the process (a check, a rule, a hook, a tool). Count
the guardrails too: keep the hooks that catch real faults, trim the ones that only cost rewording.
**A guard earns its place** (Ian 26 Dec #164099; the rule, being built in kor gates): each guard is judged weekly from
its refusal log (oversight.GuardRefusal); a guard wrong on more than a third of its judged refusals is flagged for cut; no
new guard goes in without one coming out; a guard that fails two rounds of fixes goes to the hard-problem lane (4).

## 8. Spend is watched weekly

Ian checks claude.ai -> Settings -> Usage at a fixed time each week; the lead says early when a deliverable is
running heavy, before the allowance is gone, never after.

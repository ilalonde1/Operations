# Working rules for this repo

## OUR NORTH STAR (Ian, 31 Dec 2026). Read it before starting anything; a piece of work that breaks one is off course.

**Build KOR apps that are right, simple and finished, without Ian having to catch the mistakes.** The framework is the assembly
line, the apps are the cars; these ten hold for both.
1. **Keep it simple.** The simplest thing that works wins.
2. **Look, never guess.** Open the real thing first; what was not looked at is said to be so.
3. **Use what we have.** Search, then extend or cut; never a second one beside it.
4. **Read once, use many times.** Save what was read, use the saved copy, and check first that it is still current.
5. **Find everything, then fix once.** One look, one list, one round of fixes.
6. **Mend, never start over.** Fix only what is wrong, check only what the fix touches.
7. **Try small and fast.** Hard problem: a sandbox, a score, quick tries; then plug it in.
8. **When unsure, assume and mark it,** so that an engineer can confirm or change it.
9. **The builder never judges it.** Someone else checks the finished work against the real source.
10. **Finish it.** One thing at a time; done means someone can use it.

These exist because each one was broken, at cost, on 2026-08-15. They are gates, not advice.

**What a machine enforces, since 31 Dec 2026 (Ian, #168665: "cut it down to the five"):** a helper starts only on a brief a
fresh reader passed (`kor plan-review`); since 1 Jan 2027 (#171943) a lead changes no file in a KOR repo, and starts no
helper that can, until Ian has typed ok to a list of 3 to 8 lines of what he will get, and since 2 Jan 2027 until every source of the job is read.
Write the list to `lanes/<date>/BRIEF-<NAME>.md`; under it a line `Sources:` and below that, one a line, every file, folder (or `folder/*.cs`), PDF (or `x.pdf pages
1-12`), record (`#123`) and board row (`row 123`) the job needs, or `none`. Run `kor plan-review list <file>`, end the reply with its lines and kor's Sources line, and stop:
only ok, yes, go or lfg alone on his first line opens it. Open each source whole with the Read tool, here or by a read-only helper, before or after his ok (what a shell
prints does not count); one that need not or cannot be opened gets a line `skip: <thing> - <reason>` under Sources, and the same command again, which keeps his ok. kor counts
them itself and gives him one line: read 52 of 52, skipped 0. A file about to be changed that nobody named must have been read whole too. A source nobody named is yours
to hold: nothing catches it, so name what the job stands on, past decisions first; of a long PDF only the pages, because what is named is read whole. What is certain
to change a file is stopped until then; any other command runs, the repo is compared right after it, and a file it changed is put back first. When the job is
done, end the reply with the same lines, each with [x] and its proof: that ends the job, and the next one needs its own list (a second job begun
before that is yours to hold: nothing catches it). Free without an ok: briefs and `docs/codex`, .md and .txt notes under `lanes/`, a handover he asks for, what git
ignores, everything outside the 8 repos (but not the .claude settings that could switch
this off, nor the kept lists), a running helper's own calls; a short list of commands is never allowed (`kor enforce`); every commit is reviewed before
it lands on a server; a fresh reader looks at the message before Ian sees it (a done claim not proven, a thing he already said, a
handover without its text); saving runs by itself and stops nobody. Every other rule here is yours to hold: nothing will stop you.

## 1. Search before you build. Say what you searched.

Before writing any script, tool, or command that walks files, reads models, or talks to the share,
grep for prior art and **state in your reply what you searched and what you found**. Start with:

    tools/                          scripts that already do this
    ../KOR.Drafter/db/tools/        corpus and verification tooling
    docs/                           what has already been measured

"I built X" without a sentence naming what you checked first is a defect, whatever X does.

What this cost: a second corpus walker was built while `tools/Measure-EtabsCorpusRules.ps1` sat in
this repo, having already produced the 1,126-model analysis it was duplicating. Ten minutes of VPN
walk, one wedged process, and a lesson re-learned that `db/tools/verify_e2k_claims.ps1` states in
its header: *Get-ChildItem -Recurse over SMB is unusably slow.*

⚠ **It cost again on 2026-10-08, three times in one session, so it is a hook now.** A whole
early-signal wiring plan was rewritten while `docs/KOR-EarlySignal-CoverageGap-2026-09-10.md` —
which had already measured the gap (13 of 56 municipalities, Metro Vancouver 4 of 21), probed
Richmond, New Westminster, North Vancouver and Burnaby, characterised the zoning-overlay false
positive, written the hunt order and promoted three tools into `tools/BdSourceCoverage/` — sat
unread. A deploy script was nearly rebuilt over `publish-opportunities.ps1`. "US coverage is zero"
was reported while California had been live for weeks. **Ian found all three, not the search**, and
asked the only question that matters: *"Should I trust you? The answer is no. So how do we move
forward constructively?"*

`tools/claude_prior_art_guard.py` **denied a Write that creates a file under `docs/`,
`tools/`, `Schema/*.sql` or `db/*.sql` unless this session has already listed that directory or
run a content search sharing a word with the filename.** Reading one file does not count — going
looking is the whole point. It carries, in its own header, the properties it checks, the ones it
does not, and two same-class faults it would miss: mentioning a path in any command satisfies the
directory check, and searching the right place with the wrong word still ends in a false absence.
That hook was retired on 14 Dec 2026 on Ian's keep-or-cut yes (#154294) and the file deleted: nothing
now refuses a new file under `docs/` or `tools/` without a search first; the plan review asks
whether the work already exists, for a helper's brief only.

The pattern worth generalising, because this is now the third time it has held: **everything Ian
catches is a claim about ABSENCE; everything caught without him comes from a mechanical check.**
Trust a number shown with the command that produced it. Do not trust "there is no X".

## 2. Read the artifact you were given before generating a new one.

If the user has handed over a report, a scan, a measurement — read it and say what it already
answers before running anything. Most "we should measure X" turns out to be measured.

What this cost: a full-volume scan was started to find out whether reference models declare their
units. The answer was in the analysis the user had linked an hour earlier: 936 in inches, 159 in
feet, 29 in millimetres, 2 in metres — all 1,126 of them.

## 3. Never hand over a command you have not run or verified.

Before giving the user anything to paste: confirm the path exists **on the machine that will run
it**, and that its dependencies are there. If you have access to that machine, run it yourself
instead of handing it over.

You usually do have access. `\\Kor-fs01\C$`, `E$` and `Projects` are reachable. WinRM is blocked,
but `Invoke-CimMethod -ComputerName <host> -ClassName Win32_Process -MethodName Create` starts a
process remotely over RPC and works.

What this cost: a command with a repo-relative path, handed to the user on a file server with no
repo and no .NET.

## 4. Push filters to the filesystem, not to LINQ.

`Directory.EnumerateFiles(root, "*.e2k", ...)` lets the OS filter. `EnumerateFiles(root, "*.*")`
followed by a `.Where()` enumerates every file on the volume. On the projects share that is the
difference between seconds and never.

## 5. Verify the artifact, not your reading of it.

Check the shipped PDF as text, not the HTML it came from. Check the workbook by opening it, not by
reading the writer. Check that an edit landed by reading the file back — a scripted replace that
silently no-matches will pass an aggregate "did anything change" test while the thing you meant to
change did not.

What this cost: a stale claim survived a correction because the text it targeted had been reworded;
a rebuilt PDF still carried a sentence the source had already fixed, because Edge caches file://
URLs.

## 6. When told to stop, stop everything.

Background test runs, watchers and scans count. "I'll stop after this finishes" is not stopping.

## 7. Never write a C# regex through a non-raw Python string.

`\b` in a Python string is a BACKSPACE, U+0008. It converts silently — no warning, unlike `\s`
and `\d`, which at least raise a SyntaxWarning. The C# then holds an invisible control character
where a word boundary was meant, the pattern matches nothing, and every part of it tests fine in
isolation.

What this cost: a diaphragm check that never fired, an hour hunting an innocent `LinesOf` call,
and a Codex brief written around a hypothesis that was wrong. Also a mangled `\bin\Debug\net8.0`
path in a PowerShell script, from the same cause.

Use the Edit tool for anything containing a regex or a Windows path. If a script must generate
it, use a raw string (`r"..."`) and read the file back to confirm what landed.

## 8. One artefact, one place, one name. Every time.

A Codex brief goes in `docs/codex/` and is called `CODEX-<TOPIC>.md`. Nothing else, nowhere else,
no exceptions for "this one is different".

The same holds for anything produced more than once: pick the convention the repo already has,
find where the previous ones went before writing a new one, and put it there.

What this cost: forty Codex artefacts across SIX conventions — seventeen as `CODEX-*.txt` in the
repo root, seventeen as `docs/codex-*.md`, one `docs/audit-2026-08/codex/BRIEF-*.md`, one
`docs/map-audit/CODEX-PROMPT.md`, one `docs/KOR-BD-Enrichment-Fix/Phase1-Codex-Brief.md`, and
responses landing on the Desktop as `.md` or `.txt` depending on the day.

The filing is not the point. The point is what it proves: on the single most repeated artefact in
this repo there was **no procedure** — every instance was decided fresh, from nothing. A method
that cannot hold a convention it has used forty times will not hold one under pressure, and the
same session that scattered these chased one symptom at a time for four days instead of
characterising the fault once. Consistency on the small, boring things is the evidence that there
is a method at all.

Before creating any recurring artefact: `find . -iname "*<thing>*"` first, and match what is there.

## 9. Before the first fix: ground truth, a harness, and a picture.

On any problem expected to take more than an hour, three things exist BEFORE the first code change,
and the reply that starts the work names all three:

1. **The data is local.** Nothing that gets read on every iteration is read over SMB or the VPN.
2. **One command measures EVERY deliverable.** Not the one being worked on — all of them, and the
   other project too. If a fix can break something without the harness saying so, the harness is
   not finished.
3. **The output has been LOOKED AT**, rendered, not counted. `takeoff model-render` (once `plan_sheet.py`)
   draws every storey on one sheet in a second.

What this cost: on 2026-08-27 each iteration re-read 139 DXFs across the VPN — four minutes a
turn, for hours, until Ian said "PULL THE DXFs LOCAL". Copying them took twenty-six seconds and
made a full two-model regeneration take thirty-seven. In the same session every change was measured
against ONE of the two deliverables, so four separate fixes each repaired one model and silently
broke the other. And every fault for two days was found by the engineer opening the file or by Ian
sending a screenshot, because the checking was count tables — while a rule in this file already
said to render it and look.

## 10. Two regressions means STOP and characterise.

A fix that repairs one thing and breaks another is information the first time. The second time, the
model in your head is wrong, and every further patch is a coin flip that costs an hour.

Stop touching the code. Write down what the system actually is — the entities, how they relate, and
the single rule that has to hold — and find every place the code contradicts it. Then fix it once.

What this cost: four days on ONE question — which storey a member belongs to and whose building it
is — as a sequence of single-symptom patches. Three rules that were each defensible alone and
mutually inconsistent together; fixing any one of them broke the other two. The characterisation
that should have come on day one was finally written as
`docs/codex/CODEX-DXF-TO-ETABS-WHOLE-SYSTEM-AUDIT.md`, and only because Ian demanded it.

## 11. On the SECOND instance, stop fixing and build the thing that finds them all.

Rule 10 says stop and characterise. This is the part that was still missing: the characterisation
is not a paragraph, it is **a test that fails on every instance at once**. Until that exists, no
more fixes.

The trigger is mechanical, so there is nothing to judge:

> Two symptoms with the same shape → name the class in one sentence → write the check that would
> have caught both → only then fix.

If the sentence will not come out, that IS the finding: the class is not understood yet, and the
next fix is a guess.

What this cost: on 2026-08-31 the stack merge gave every member one label its whole height, which
breaks **every reader keyed on an object name**. That sentence was knowable at the second instance.
Instead it was found EIGHT times, one symptom at a time, over two days — the report counts, the
publish gate refusing a correct model, the coverage audit, the benchmark against her own model, the
plausibility heights reading a wall at 454ft, the sheet ledger crediting one drawing with 32
storeys, the baseline counts, and finally building attribution, where the merge ran before the
building cut and let 2,591 of the towers' members into the YMCA's model. Every one was green until
somebody happened to look.

The check that finds them all is `StackMergeChangesNothingButLabelsTests`: build the same job with
the merge on and off, and assert everything the engineer can see is identical — every (kind,
position, storey, section) placement, the counts she reads, how many members the cut removed as
somebody else's, and which drawing each storey came from. Object names and object counts are the
only things allowed to differ.

It took ten minutes and found a NINTH instance within seconds of existing, on the other building,
which nobody had looked at. Built at the second instance it would have replaced two days of this.

**A differential harness is the tool.** Where a change is supposed to alter one property and nothing
else, run it both ways and diff everything else. That applies well past this merge: a cut, a rename,
a reorder, a unit change.

⚠ **AND THE CHECK MUST STATE WHAT IT COVERS AND WHAT IT DOES NOT.** This rule has one failure mode
and it bit immediately: naming the class wider than the check. The harness was called "everything
the engineer can see" and was a site-model diff of placements, counts and the sheet ledger — no
spans, no materials behind a section name, no workbook, and never the per-building deliverable it
actually ships. A broad name on a narrow check is worse than no check, because the next person reads
the name and stops looking.

So every harness written under this rule carries, in its own summary: the properties it compares,
the properties it does not, and at least one same-class fault it would NOT catch. If that list
cannot be written, the class is still not understood.

A differential also cannot see a fault present in BOTH runs. Where that matters, the harness is the
second gate and an invariant on the finished file is the first.

## 12. A truncated command cannot support a claim about the whole.

If the command contains `head`, `tail`, `grep -m`, `sed -n '1,Np'` or `Select-Object -First`, the
words **all**, **every**, **none**, **only** and any range or distribution are off the table — and
so is closing a finding. To claim something about the population, run something that counts it:
`| wc -l`, or `| sort | uniq -c`. Then state it as **X of Y**, which forces you to have Y.

What this cost: on 2026-09-01, `grep -oE "implied thickness..." report.txt | head -5` was read and
the finding written from it said *"all 37 measure 3.1–3.4 in"*. The command said 5. The real
distribution had five outlines at **4.3 in** — above the 4-inch minimum the whole argument rested
on — so a defect was marked CLOSED on evidence that never supported it, and the engineer's own
report was telling her 4.3 in for linework she would have gone back to five locations to find.

It was caught by an audit, not by anything in the loop. So it is a hook now:
`kor capture-tool` (until 14 Dec `claude_bash_sample_guard.py`) stamps a cut search or list as a sample
(since 15 Dec; a page of a file or the end of a build is not stamped), in the same text the
claim gets written from. Silent when the command already counts the population.

⚠ The general lesson is the one this file keeps proving: **a rule that lives only in prose loses to
momentum.** Rule 7 is the one repeat offence that actually stopped, and it stopped because
a gate blocked the command (`claude_bash_guard.py`, later kor enforce; deleted 31 Dec 2026, #168665, so it stands on you now). Recognising a mistake afterwards costs nothing and
changes nothing; the gate is what changes the next action.

## 13. A piped build has the pipe's exit code, not the compiler's.

`dotnet build … 2>&1 | tail -30` exits 0 when `tail` exits 0. The four errors are in the
output; the exit code says green. Everything downstream then runs on whatever binaries were
already there, and every check passes against the previous code.

What this cost: on 2026-10-14 four CS0104 errors were reported as a green build. The filtered
gates ran on the 12:22 binaries and passed, the render harness wrote five fresh PNGs from the
old code, and all five were read and reported as the new screens. Ian: "I won't stand for this
today." Rule 5 in prose did not hold against momentum, so it was a hook
until 31 Dec 2026 (#168665). Nothing refuses a piped `dotnet build`, `test` or `publish` now. Prefix with `set -o pipefail &&`, read `${PIPESTATUS[0]}`, or do
not pipe. And after any build, prove the binary carries the change before trusting what runs on
it: .NET string literals are UTF-16 in the assembly, so grep for the UTF-16 bytes, not ASCII.

## 14. A decision Ian has made is not re-decided inside a brief.

No Anthropic API in the BD Director / knowledge work. Extraction, relations, the weekly brief,
anything that "asks Claude": the platform exports the inputs to a file, Claude writes the output in
its own session, a CLI verb imports it. Nothing on APP01 calls api.anthropic.com for this work, and
Claude never tells Ian to buy credits.

What this cost: on 2026-10-14 the first 9d draft put claim extraction on the MCP server through the
API. Ian: "Why would we EVER use the API for this?" It was rewritten. The next day the 9e brief put
the Director's weekly brief on the server through `AskService` at runtime — on the reasoning that
`/ask` and the COO card already did — as a decision line inside the brief, where it would not be
challenged. It shipped, was fired five times, and Ian was told to buy credits. "WHY THE FUCK ARE YOU
USING THE API? WE TALKED ABOUT THIS." "You KEEP going back to it." "This is nearly constant fighting
against you to get things done."

The general fault: a decision the user has already made, re-decided by drawing a finer line than he
drew, and written into a document instead of asked in chat. The line is his, not Claude's. Any
design that would call the API stops, says so in one sentence in chat, and proposes the in-session
equivalent. It was a hook until 14 Dec 2026 (`tools/claude_api_guard.py`, lifted only by a user message
containing `IAN-APPROVED-API-USE`); the check was dropped on Ian's word that day ("drop 4 - I will
eventually use the api", #155899). Nothing mechanical refuses an API call now and that phrase lifts
nothing; the rule stands until Ian changes it. The existing `/ask` and COO card are Ian's call, not precedent.

## 15. HOW WE BUILD IS EDICT: the process is a product.

Ian, 31 Oct 2026: "The ability to develop efficiently is just as or more powerful than the applications that are
built" - and "only so far as it doesn't cut IQ". The method is `docs/HOW-WE-BUILD.md`, binding on every session:
- The swarm stays (a module per session, a lead holding the plan), but runs lean: workers report only at DONE or
  for a DECISION; status lives on the oversight board, not in messages; the lead keeps its context small.
- Wisdom lives outside sessions (rules, memory, hooks, checks, KorStandards, RESUME notes). Sessions run a
  deliverable or a day; a real handover before any restart; a fresh session answers five questions from it first.
- Faults are caught before the expensive step: read checks, then offline replay, then Revit. Checks read what was
  built, not only our requests.
- Every piece of work starts with goal, done-when and budget. Every deliverable ships with a scorecard (cost,
  reruns, faults caught by checks vs by people, messages per decision) and a ten-minute review.
- Ian hears three things only: a change to a deliverable, a decision that is his, an answer to what he asked.

What it cost not to: 30 Oct, Halifax v4 shipped right but exhausted a 20x weekly allowance and $1,000 of credits -
six sessions days old, every message relayed through the lead, four full reruns, side threads reported as news.

## 16. One kind of mistake is cured by the loop.

The page is `C:\VIsual Studio Projects\Framework\docs\THE-LOOP.md` (Ian, 29 Dec 2026: "YES!!!" to making it permanent).
Read it before fixing a kind of mistake in how a program reads, measures or judges. Before the first change, have:
ONE kind of mistake; a score, X of Y, over several jobs; a pass mark that does not move; one job set aside unopened.
Then one change at a time, scored, kept or undone. Codex checks it before it goes in (the Framework lead starts Codex).
A helper's brief without these parts is sent back by kor plan-review, unless it says in one line why the loop does not fit; in your own plan they are yours to hold.

## Environment facts worth not rediscovering

- Rules live in `KorStandards` on `KOR-APP01\SQLEXPRESS`, schema `analysis`. A missing rule stops a
  production run by design; there is no fallback value.
- Migrations live in `C:\VIsual Studio Projects\KOR.Drafter\db\`, not in this repo.
- **The DB system:** `KOR-APP01\SQLEXPRESS` holds ONE MS SQL database per app, KOR and personal alike (KorStandards,
  KorOpportunitiesDb, KorInspections, KorNetworkOps ... and IanBrain, JoeBrain, TraderBrain, VentureBrain, DemoStudio).
  Each has its own SQL login (never a Windows user); its scripts live in its owning repo's `db\<Database>\`.
  LocalDB is for design-time and tests only. A new store is a new database here, created by Ian as sa: never
  propose another engine without reading `SELECT name FROM sys.databases` first (2 Nov: SQLite, then LocalDB, were
  proposed for a board without looking; Ian: "You're not aware of our DB system???").
- **Every new board row carries a Budget** (KorStandards 163, 2 Nov - Framework F2): `oversight.Commitment` refuses a
  row added without one (CK_Commitment_Budget). Goal = What, finish line = DoneWhen, Budget = time, runs and what it
  may read. Rows from before 163 keep NULL. Each lead's rows are shown at session start; work them to zero.
- **Every commit is reviewed before it is pushed** (Framework F3, 2 Nov): a commit made
  after 2026-11-02 19:36 with no 'approve' in `oversight.Review` is refused, by fs01 itself for the 6 repos there, by the local
  pre-push hook for Operations and KOR Inspections Bookings (GitHub). Before pushing, run
  `python -I "C:/VIsual Studio Projects/Framework/tools/kor_review.py" review` in the repo ONCE over your whole
  unpushed range, before push: one fresh `claude -p` session reviews the range (one session per linear unpushed
  range, #132094) and records its verdict. Never review after each commit (row 10474; nothing
  refuses it since 31 Dec 2026); a re-review after 'changes' is allowed.
  On 'changes', fix and commit again - never `--no-verify`. Verdicts: `kor_review.py verdicts`, or
  `oversight.vw_ReviewNow`.
- The full test suite takes about **7 minutes** because ~20 of its tests rebuild both reference
  buildings from real drawings. Do not start one and then keep editing.

  Measured 2026-08-29, and it is faster than the 10–14 minutes this said before — the drawings are
  mirrored locally now (`DrawingCache`) instead of being read over SMB every run:

      dotnet test --filter "Speed!=Slow"    every edit           22 s   (678 tests)
      dotnet test                           geometry + publish  6m56s   (731 tests)
      …App/EngineeringTools.Tests           the WPF side         15 s   (443 tests)

  So the iterate-and-check loop is under forty seconds for both suites, and the seven-minute run is
  only owed on geometry changes and before a publish.

  **Geometry work always runs the full suite.** The coverage ratchets in `ModelCoverageTests` are
  the only thing that catches a member read on one build and lost on the next, and they may only
  come down.

  A needless full run costs more than its seven minutes: it holds the build output lock, so the next
  edit cannot compile — and nothing else can even be committed while it runs. On 2026-08-24 roughly
  a third of the runs were for PowerShell and document changes that no C# test touches, and one of
  them wedged a testhost.

  ⚠ But the full run finds things the filter cannot, and not only geometry. On 2026-08-29 it failed
  on `ATaggedSheetOnlyMatchesItsOwnBuilding`, which passes on its own: `PlanSheetNaming.Vocabulary`
  is a public mutable STATIC, xUnit runs test classes in PARALLEL, and another class was setting it
  to a different practice's words mid-test. It had failed twice before and been written off as
  unexplained. **A test that passes alone and fails in the suite is shared state, not luck** — look
  for a static before looking anywhere else.
- `\\Kor-fs01\Projects\Projects` is `E:\Projects\Projects` on the server itself.
- FS01 has no .NET runtime. A self-contained single-file publish
  (`-r win-x64 --self-contained -p:PublishSingleFile=true`) runs there without installing anything.

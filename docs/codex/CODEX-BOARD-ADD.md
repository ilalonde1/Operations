# CODEX-BOARD-ADD - add a board row in one call: `kor board add`; and oq.py -i takes a C:/ path

Worktree: `C:\VIsual Studio Projects\Operations-board-add`, branch `board-add` at Operations develop 07c8c6cf.
Work ONLY in this worktree. Commit there normally (the installed git hooks run and their own capture writes are
allowed); do not push, do not install, do not change settings or hooks. Database: the tests' own rolled-back writes
only - never add a real board row. **Do not run the full test suite** (the coordinator runs it alone afterwards);
run the classes you touch by `--filter`. About 60 minutes.

## Why (board row 2418)
Ian 27 Nov, after adding row 2417 took 11 tool calls: "Fuck all this fucking around just trying to add a row in the
to-do db" / "Add this as per our process". The row's three faults: (1) no kor verb adds a board row - a session reads
`sys.columns`, hand-writes a .sql and runs `oq.py -i`; (2) kor whole refused the write on a false flag - SHIPPED 28 Nov
(kor whole rounds 6/6.2), not in this job; (3) `oq.py -i` with a forward-slash path fails in sqlcmd ("file C: Access
is denied"). This job is (1) and (3).

## What exists (verify every line)
- The board: `KorStandards.oversight.Commitment` (columns Id, Owner, What, DoneWhen, DueLocal, DueUtc, State,
  BlockedOn, Evidence, RecordedBy, RecordedAtUtc, UpdatedAtUtc, ClosedAtUtc, Budget; Owner/What/DoneWhen/State/
  RecordedBy/RecordedAtUtc NOT NULL; constraint CK_Commitment_Budget refuses a new row with no Budget). Find how kor
  already reads it (the board part of `kor start`, `Kor.Operations.Framework/Start/` and its board store) and which
  login it uses (the Board login the budget stop writes with: `Kor.Operations.Framework/Budget/BudgetStore.cs`).
- kor verbs: `Kor.Operations.Framework.Cli/Program.cs` dispatch plus one `Program.<Verb>.cs` per verb
  (`Program.Budget.cs` is a small recent example). `--help` text lives with the verb.
- The plan-review gate on new board rows (Framework rows 1310/1311): `C:\VIsual Studio Projects\Framework\tools\
  plan_review_guard.py` refuses an `oq.py -i <file>` that inserts into oversight.Commitment unless a fresh reviewer
  said `VERDICT: GO` on that file's exact text. Its store: `%TEMP%\claude-plan-reviews\<sha>.txt` (or
  `PLAN_REVIEW_DIR`), `<sha>` = sha256 of the text with all whitespace runs collapsed to one space (`text_sha`,
  plan_review_guard.py:72-73); a verdict is the LAST line matching its `VERDICT` regex (:60-61, `stored_verdict`
  :76-82). Review command: `python -I "C:/VIsual Studio Projects/Framework/tools/plan_review_guard.py" review <file>`.
  A new verb that adds rows must NOT become a way around this gate.
- `tools/SqlQuery/oq.py` (87 lines): `main` (:56) passes `-i <path>` to sqlcmd unchanged.

## The change
1. `kor board add --owner O --what W --done-when D --budget B [--state open|blocked] [--blocked-on X]
   [--evidence E] [--recorded-by R] [--file F]`. `--file F` holds the same fields as `Key: value` blocks (Owner, What,
   DoneWhen, Budget, ...; a value may run over lines until the next `Key:`), for text too long for a command line.
   RecordedBy defaults to `"<module-or-folder> session <first 8 of CLAUDE_CODE_SESSION_ID>"`. One INSERT, then the row
   read back by its new Id; prints `board row N added (Owner: O) [state] <What cut to 120>` and exits 0. Missing
   Owner/What/DoneWhen/Budget -> exit 2 naming the field, nothing written. A value longer than its column (read the
   sizes: KOR.Drafter db/137 - Owner nvarchar(60), RecordedBy 100, BlockedOn 400 - and db/163 - Budget 400; check the
   others in sys.columns) -> exit 2 naming it, never a silent truncation by a sized parameter. `--state blocked`
   without `--blocked-on` -> exit 2 (CK_Commitment_Blocked would refuse it). A database error -> exit 1 with the
   error, never a partial row.
   `--file` format, unambiguous: a field starts ONLY at a line beginning with one of the known keys followed by `:`
   (Owner, What, DoneWhen, Budget, State, BlockedOn, Evidence, RecordedBy); each key at most once (a duplicate -> exit
   2); any other `Word:` line start is part of the value; a value line that would itself start with a known key ->
   exit 2 naming the line. A file starting with a UTF-8 BOM -> exit 2 ("save without a BOM"), because the Python
   reviewer hashes the BOM and a C# read would drop it.
2. The plan-review gate, kept: before writing, build the row's CANONICAL TEXT (for `--file`, the file's text; for
   flags, the fields as `Owner: ...\nWhat: ...\nDoneWhen: ...\nBudget: ...` plus any optional ones, in that order) and
   require a stored `VERDICT: GO` for its `text_sha` in the plan-review store, read exactly as plan_review_guard.py
   reads it (same collapse, same store dir rule, same verdict regex - port the three exactly: Python `str.split()`
   also splits on U+001C-U+001F and other characters .NET `char.IsWhiteSpace` does not, so list Python's set and use
   it; Python `tempfile.gettempdir()` tries TMPDIR, then TEMP, then TMP, while .NET `GetTempPath` reads TMP first, so
   resolve the default store folder in Python's order; prove the C# sha equals Python's for at least 5 texts - tabs,
   CRLF, non-ASCII, a U+001F, and a canonical text built from flags - and the default folder equals Python's
   `store_dir()` on this PC). No GO: write the canonical text to `%TEMP%\kor-board-add-<sha12>.txt`, exit 3 and
   print the one review command to run on that file, then the same `kor board add --file <that file>` to run after.
   `CHANGE`: exit 3 and print the review file's path. So a new row costs: write, review, add - three calls, not 11.
3. `oq.py -i`: the path after `-i` (and `-o` if present) with `/` turned into `\` before sqlcmd sees it; a relative
   path unchanged otherwise. Its test: `--dry-run-argv -i C:/x/y.sql` shows `C:\x\y.sql` in argv.
4. Header (office rule 11) on the verb: what it covers, what it does not (it does not judge whether the row is a good
   row - the reviewer does; it does not cover rows written by raw SQL), and one same-class fault it would still miss.

## Cases first (commit A, red at base), then the change (B), then the response (C)
In a rolled-back transaction on the verb's own login (`BrainDb.OpenRolledBack(Login.Board)` - the default is
Login.Brain, BrainDb.cs:126), with `PLAN_REVIEW_DIR` pointed at a temp folder:
- round trip: the canonical text built from flags, written to a file and given back with `--file`, parses to the
  same fields and the same sha; a duplicate key, a value line starting with a known key, and a BOM file -> exit 2;
- over-length Owner -> exit 2; `--state blocked` without `--blocked-on` -> exit 2; with it -> added blocked;
- a forced database error (e.g. a closed connection) -> exit 1, no row;
- flags + a GO file for the canonical text -> row added, Id printed, read back equal (all fields);
- `--file` with multi-line What -> same; the file's text is what is hashed;
- no review file -> exit 3, nothing written, the printed file holds the canonical text and its sha matches;
- a CHANGE review -> exit 3, nothing written; a GO followed later by CHANGE in the same file -> CHANGE wins (last line);
- missing Budget -> exit 2 naming Budget, nothing written;
- C# `text_sha` equals Python `text_sha` for three texts (one with tabs/CRLF, one with non-ASCII);
- oq.py: forward-slash `-i` path is converted; a backslash path is unchanged.

## Proof and hand-back
- Red first, then green: the filtered classes, totals quoted. Every piped build/test sets `set -o pipefail`. The verb's
  usage literal found in the built kor DLL (UTF-16, `tools/verify_built_strings.py`).
- `git diff --stat 07c8c6cf..HEAD`.
- Hand back `docs/codex/CODEX-BOARD-ADD-RESPONSE.md`: commits; red-then-green per case; the exact three-call flow as a
  session would type it (bash), with real output from a rolled-back run; covers / does not cover.

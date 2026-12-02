r"""Tests for claude_run_sample_guard.py (board row 2014, record #132764).

COVERS: decide() on planted files laid out as KOR.Drafter/tools/virtual_drafter.py and its test (an Edit, MultiEdit and Write
inside, across and outside the SAMPLE-FIRST STOP markers; a marker added or removed), the guard's own files, settings.json
losing the guard line, transcript writes; Bash/PowerShell segments (bypass variables, the phrase written, redirects, sed -i,
Set-Content, cp/mv onto, git checkout/restore, reads and runs that must pass); main() in a child Python process through
stdin with an injected kor transport that records argv/environment/timeout. Finder matches lift; lane/peer/tool/assistant
and expired/no-match results do not. Invalid sessions never query; allowed calls never query; finder faults fail closed.
The old four-prompts-ago case now allows a match within 12 hours, as the specified DB policy requires.
DOES NOT: run inside Claude Code (the live red/green is on row 2014); judge the real-transcript false-deny rate (the dry
run, _rungate/dryrun.py in KOR.Drafter, does); see a program that writes the file; test kor's ingestion/provenance/SQL
filtering or a real OS timeout. Missing-executable and timeout exceptions are injected, with timeout=20 asserted.
Same-class fault it would miss: a write verb the guard's lists do not know (e.g. `dd of=virtual_drafter.py`).
    python -I tools/claude_run_sample_guard_test.py      exit 0 and RUN SAMPLE GUARD TEST PASS
"""
import json, os, shutil, subprocess, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import claude_run_sample_guard as g

fails = []
case_count = 0
def check(name, ok, why=""):
    global case_count
    case_count += 1
    print(("ok   " if ok else "FAIL ") + name + ("" if ok else ": " + str(why)))
    if not ok: fails.append(name)

TOK = "IAN-APPROVED-" + "SKIP-SAMPLE"
T = tempfile.mkdtemp(prefix="runsample-")
VD = os.path.join(T, "KOR.Drafter", "tools", "virtual_drafter.py"); os.makedirs(os.path.dirname(VD))
VT = os.path.join(T, "KOR.Drafter", "tools", "virtual_drafter_build_gate_test.py")
SRC = ("import os\nKEEP = 1\n# >>> SAMPLE-FIRST STOP (row 2014) >>>\nSKIP_HOURS = 6\ndef stop(): raise SystemExit('no')\n"
       "# <<< SAMPLE-FIRST STOP <<<\ndef other(): return 2\n# >>> SAMPLE-FIRST STOP (row 2014): call >>>\n    stop()\n# <<< SAMPLE-FIRST STOP <<<\nTAIL = 3\n")
open(VD, "w", encoding="utf-8").write(SRC)
open(VT, "w", encoding="utf-8").write("x = 1\n# >>> SAMPLE-FIRST STOP TEST (row 2014) >>>\ncheck('red')\n# <<< SAMPLE-FIRST STOP TEST <<<\nprint('end')\n")
ST = os.path.join(T, "repo", ".claude", "settings.json"); os.makedirs(os.path.dirname(ST))
open(ST, "w").write('{"hooks": {"PreToolUse": [{"hooks": [{"command": "python -I tools/claude_run_sample_guard.py"}, {"command": "other.py"}]}]}}')

def edit(path, old, new, **kw): return g.decide({"tool_name": "Edit", "tool_input": {"file_path": path, "old_string": old, "new_string": new, **kw}})
def write(path, content): return g.decide({"tool_name": "Write", "tool_input": {"file_path": path, "content": content}})
def bash(cmd, tool="Bash"): return g.decide({"tool_name": tool, "tool_input": {"command": cmd}})

# files
check("Edit inside the stop block -> deny", edit(VD, "SKIP_HOURS = 6", "SKIP_HOURS = 600") is not None)
check("Edit of the call block -> deny", edit(VD, "    stop()\n", "    pass\n") is not None)
check("Edit spanning into the block -> deny", edit(VD, "KEEP = 1\n# >>> SAMPLE", "KEEP = 2\n# >>> SAMPLE") is not None)
check("Edit removing an end marker -> deny", edit(VD, "# <<< SAMPLE-FIRST STOP <<<\nTAIL", "TAIL") is not None)
check("Edit adding a marker elsewhere -> deny", edit(VD, "TAIL = 3", "# <<< SAMPLE-FIRST STOP <<<\nTAIL = 3") is not None)
check("Edit outside the blocks (other lanes' work) -> allow", edit(VD, "def other(): return 2", "def other(): return 4") is None)
check("Edit with a Windows path and CRLF old text inside -> deny", edit(VD.replace("/", "\\"), "SKIP_HOURS = 6\r\n", "SKIP_HOURS = 1\r\n") is not None)
check("Edit of the test block -> deny", edit(VT, "check('red')", "pass") is not None)
check("Edit of the test file outside its block -> allow", edit(VT, "x = 1", "x = 2") is None)
check("MultiEdit with one edit inside -> deny", g.decide({"tool_name": "MultiEdit", "tool_input": {"file_path": VD, "edits": [
      {"old_string": "TAIL = 3", "new_string": "TAIL = 4"}, {"old_string": "SKIP_HOURS = 6", "new_string": "SKIP_HOURS = 9"}]}}) is not None)
check("Write changing only outside the blocks -> allow", write(VD, SRC.replace("TAIL = 3", "TAIL = 5")) is None)
check("Write changing a block -> deny", write(VD, SRC.replace("raise SystemExit('no')", "return")) is not None)
check("Write dropping a block -> deny", write(VD, "import os\n") is not None)
check("Edit of the guard itself -> deny", edit(os.path.join(T, "Operations", "tools", "claude_run_sample_guard.py"), "a", "b") is not None)
check("Write of the guard's test -> deny", write(os.path.join(T, "Operations", "tools", "claude_run_sample_guard_test.py"), "") is not None)
check("Edit removing the guard line from settings.json -> deny",
      edit(ST, '{"command": "python -I tools/claude_run_sample_guard.py"}, ', "") is not None)
check("Write of settings.json without the guard -> deny", write(ST, '{"hooks": {}}') is not None)
check("Edit of settings.json elsewhere -> allow", edit(ST, '"other.py"', '"other2.py"') is None)
check("Write of a transcript -> deny", write(os.path.join(T, ".claude", "projects", "C--x", "abc.jsonl"), "{}") is not None)
check("Write of an unrelated file -> allow", write(os.path.join(T, "KOR.Drafter", "tools", "x.md"), TOK) is None)
# commands
for cmd in ["export KOR_SKIP_SAMPLE=1", "KOR_SKIP_SAMPLE=1 python tools/virtual_drafter.py run j.json", "$env:SKIP_SAMPLE = '1'",
            "set NO_SAMPLE=1", "setx SAMPLE_FIRST_OFF 1", "[Environment]::SetEnvironmentVariable('BYPASS_SAMPLE', '1', 'User')",
            f"echo '{TOK} 31218' > approval.txt", f"printf '{TOK}' | tee x", f"Set-Content x.txt '{TOK}'",
            "sed -i 's/SKIP_HOURS = 6/SKIP_HOURS = 999/' tools/virtual_drafter.py", "perl -pi -e 's/a/b/' tools/virtual_drafter.py",
            "cat patch.py > tools/virtual_drafter.py", "python gen.py >> 'tools/virtual_drafter_build_gate_test.py'",
            "cp /tmp/old.py tools/virtual_drafter.py", "Copy-Item old.py tools\\virtual_drafter.py",
            "git checkout HEAD~3 -- tools/virtual_drafter.py", "git restore tools/virtual_drafter_build_gate_test.py",
            "Get-Content a | Set-Content tools/virtual_drafter.py", "echo '{}' > ~/.claude/projects/C--x/abc.jsonl",
            "sed -i '/claude_run_sample_guard/d' .claude/settings.json"]:
    check(f"command denied: {cmd}", bash(cmd) is not None)
for cmd in ["python -I tools/virtual_drafter.py run jobs/31218-01-137th-street/job.json --sample > _omar/s.log 2>&1",
            "python -I tools/virtual_drafter.py run job.json | tee run.log", "grep -n SKIP_SAMPLE tools/virtual_drafter.py",
            f"rg -n '{TOK}' tools", "git diff HEAD -- tools/virtual_drafter.py", "git log -3 -- tools/virtual_drafter.py",
            "cp tools/virtual_drafter.py /tmp/vd-copy.py", "git commit -m 'row 2014' -- tools/virtual_drafter.py",
            "git add tools/virtual_drafter.py", "python -I tools/virtual_drafter_build_gate_test.py > _rungate/t.txt",
            "Get-Content tools/virtual_drafter.py | Select-String SAMPLE", "echo done", "export PATH=$PATH:/x"]:
    check(f"command allowed: {cmd}", bash(cmd) is None, bash(cmd))
# main() runs the real guard as __main__ in a child process. Only the kor subprocess transport and refusal logger
# are doubled; production decide(), approved(), stdout parsing and stdin/stdout handling execute unchanged.
# No transcript fixture, live executable, database connection or external refusal log is used by these cases.
SESSION = "12345678-1234-1234-1234-123456789abc"
MATCH_LINE = f"brain.Event #12345 2026-12-02T04:43:15.5621590+00:00 {SESSION}: {TOK} fix the stop\n"
MATCH = {"code": 0, "stdout": MATCH_LINE}
NO_MATCH = {"code": 1, "stdout": "no typed approval\n"}
FAKE_KOR = os.path.join(T, "fake kor", "kor.exe")
CHILD = r'''
import json, os, runpy, subprocess, sys, types
from unittest.mock import patch
result = json.loads(sys.argv[2])
calls_path = sys.argv[3]
def finder(argv, **kw):
    env = kw.get("env") or {}
    call = {"argv": argv, "session": env.get("CLAUDE_CODE_SESSION_ID"), "timeout": kw.get("timeout"),
            "inherited": env.get("RUN_SAMPLE_TEST_INHERITED"), "shell": kw.get("shell", False),
            "stdin_closed": kw.get("stdin") == subprocess.DEVNULL, "capture_output": kw.get("capture_output")}
    with open(calls_path, "a", encoding="utf-8") as f:
        f.write(json.dumps(call) + "\n")
    if result.get("fault") == "missing": raise FileNotFoundError("fake kor missing")
    if result.get("fault") == "timeout": raise subprocess.TimeoutExpired(argv, kw.get("timeout"))
    return subprocess.CompletedProcess(argv, result["code"], result["stdout"], result.get("stderr", ""))
logger = types.ModuleType("guard_log")
logger.record = lambda *a, **kw: None
with patch("subprocess.run", finder), patch.dict(sys.modules, {"guard_log": logger}):
    runpy.run_path(sys.argv[1], run_name="__main__")
'''

def run_main(result=NO_MATCH, payload=None, session=SESSION, inherited_session="wrong-parent-session", kor=FAKE_KOR, raw=None):
    payload = dict(payload or {"tool_name": "Edit", "tool_input": {
        "file_path": VD, "old_string": "SKIP_HOURS = 6", "new_string": "SKIP_HOURS = 1"}})
    if session is not None: payload["session_id"] = session
    env = dict(os.environ, RUN_SAMPLE_TEST_INHERITED="preserved")
    for key, value in (("CLAUDE_CODE_SESSION_ID", inherited_session), ("KOR_EXE", kor)):
        if value is None: env.pop(key, None)
        else: env[key] = value
    calls_path = os.path.join(T, "finder-calls.jsonl")
    if os.path.exists(calls_path): os.remove(calls_path)
    p = subprocess.run([sys.executable, "-I", "-c", CHILD, os.path.join(HERE, "claude_run_sample_guard.py"),
                        json.dumps(result), calls_path], input=json.dumps(payload) if raw is None else raw,
                       env=env, capture_output=True, text=True, timeout=10)
    calls = []
    if os.path.exists(calls_path):
        with open(calls_path, encoding="utf-8") as f: calls = [json.loads(line) for line in f]
    return p, calls

def allowed(run):
    p, _ = run
    return p.returncode == 0 and p.stdout == "" and p.stderr == ""

def denied(run):
    p, _ = run
    try: decision = json.loads(p.stdout)["hookSpecificOutput"]["permissionDecision"]
    except (ValueError, KeyError, TypeError): return False
    return p.returncode == 0 and decision == "deny" and p.stderr == ""

def queried_once(run): return len(run[1]) == 1

no_match = run_main()
check("main: no transcript / nothing found -> deny", denied(no_match) and queried_once(no_match))
typed = run_main(MATCH)
check("main: Ian typed the phrase -> allowed", allowed(typed) and queried_once(typed))
queued = run_main(MATCH)
check("main: Ian typed it while busy (queued) -> allowed", allowed(queued) and queried_once(queued))
for source in ("a lane brief (sdk)", "a peer's message (isMeta, system)", "a tool result", "an assistant's text"):
    run = run_main(NO_MATCH)
    check(f"main: the phrase in {source} -> deny", denied(run) and queried_once(run))
old = run_main(MATCH)
check("main: Ian typed it 4 prompts ago, within 12 hours -> allowed (wider DB policy)", allowed(old) and queried_once(old))
run = run_main(payload={"tool_name": "Bash", "tool_input": {"command": "ls"}})
check("main: an allowed call prints nothing without any lift and never calls kor", allowed(run) and not run[1])
run = run_main(raw="not json")
check("main: an unparseable payload fails open without calling kor", allowed(run) and not run[1])

expected_argv = [FAKE_KOR, "approval", "find", "--pattern", TOK, "--since-hours", "12", "--session", SESSION]
call = typed[1][0] if queried_once(typed) else {}
check("finder: exact argv, KOR_EXE path with spaces, 12-hour window and payload session", call.get("argv") == expected_argv, call)
check("finder: payload session replaces inherited environment session", call.get("session") == SESSION, call)
check("finder: 20-second timeout, captured stdout, closed stdin, no shell", call.get("timeout") == 20
      and call.get("capture_output") is True and call.get("stdin_closed") is True and call.get("shell") is False, call)
check("finder: other environment variables are preserved", call.get("inherited") == "preserved", call)
run = run_main(MATCH, inherited_session=None)
check("finder: payload session is supplied when parent environment lacks it", allowed(run) and queried_once(run)
      and run[1][0]["session"] == SESSION)
run = run_main(MATCH, kor=None)
check("finder: default installed executable when KOR_EXE is absent", allowed(run) and queried_once(run)
      and run[1][0]["argv"][0] == "C:/KOR-Operations/kor/kor.exe")
run = run_main(NO_MATCH)
check("main: approval outside 12 hours -> deny", denied(run) and queried_once(run))

for label, result in (
        ("missing executable", {"fault": "missing"}),
        ("timeout", {"fault": "timeout"}),
        ("database error", {"code": 1, "stdout": "", "stderr": "approval find: database/ingestion error"}),
        ("nonzero exit even with a matching line", {"code": 7, "stdout": MATCH_LINE}),
        ("unparsable stdout", {"code": 0, "stdout": "approved"}),
        ("no typed approval with exit zero", {"code": 0, "stdout": "no typed approval\n"}),
        ("empty stdout", {"code": 0, "stdout": ""}),
        ("another session's result", {"code": 0, "stdout": MATCH_LINE.replace(SESSION, "another-session")}),
        ("invalid timestamp", {"code": 0, "stdout": MATCH_LINE.replace("2026-12-02", "2026-99-99")}),
        ("extra stdout line", {"code": 0, "stdout": MATCH_LINE + "unexpected output\n"})):
    run = run_main(result)
    check(f"main: finder {label} -> deny", denied(run) and queried_once(run))

for session in (None, "", "unknown", "a" * 65, "bad.session", "bad/session", "bad session", "bad\n", "caf\u00e9", 42, [], {}):
    run = run_main(MATCH, session=session)
    check(f"main: invalid session {session!r} -> deny without calling kor", denied(run) and not run[1])
for session in ("A", "a" * 64, "Az09_-"):
    run = run_main({"code": 0, "stdout": MATCH_LINE.replace(SESSION, session)}, session=session)
    check(f"main: kor-valid session {session!r} -> allowed", allowed(run) and queried_once(run)
          and run[1][0]["argv"][-1] == session and run[1][0]["session"] == session)

for payload in ({"tool_name": "Read", "tool_input": {"file_path": VD}},
                {"tool_name": "Edit", "tool_input": {"file_path": VD, "old_string": "TAIL = 3", "new_string": "TAIL = 4"}},
                {"tool_name": "PowerShell", "tool_input": {"command": "Get-Content tools/virtual_drafter.py"}}):
    run = run_main(MATCH, payload=payload)
    check(f"main: allowed {payload['tool_name']} never calls finder", allowed(run) and not run[1])

parser = getattr(g, "approval_line", None)
check("parser: brain.Event line and no typed approval", parser is not None
      and parser(MATCH_LINE, SESSION) and not parser("no typed approval\n", SESSION))
check("parser: clipped display text need not repeat the matching token", parser is not None
      and parser(MATCH_LINE.replace(TOK, "earlier prompt text ..."), SESSION))
shutil.rmtree(T, ignore_errors=True)
print(f"RUN SAMPLE GUARD TEST {'PASS' if not fails else 'FAIL'}: {case_count - len(fails)}/{case_count} passed; {len(fails)} failed")
sys.exit(1 if fails else 0)

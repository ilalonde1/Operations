"""Prove claude_api_guard.py denies the real writes and commands from 2026-10-14/15, and allows
reads, out-of-scope edits, and the same actions under Ian's explicit approval token.

Every DENY case is something that actually happened: the 9e brief line that put the Director
brief on AskService, the generator code that called it, the run-now I fired, the /ask smoke.
"""
import json
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
GUARD = os.path.join(HERE, "claude_api_guard.py")   # this checkout's guard, not the main checkout's
T = tempfile.mkdtemp(prefix="api-guard-test-")
# Row 2092 item 3: the lift is `kor approval find` on brain.Event. A fake kor answers per session: it prints kor's
# success line when the session's flag file holds a typed-approval line, else exits 1 (no typed approval). The LIVE
# case at the end runs the real kor.exe (#134749: a fake-process test can hide a dead reader).
# A .cmd fake cannot stand in: cmd.exe reads the pattern's ^ | ( ) as its own syntax. So the guard runs in a child
# whose subprocess.run is patched (the claude_run_sample_guard_test pattern); it also records the exact argv.
CHILD = r'''
import json, os, runpy, subprocess, sys
from unittest.mock import patch
flags = sys.argv[2]
def finder(argv, **kw):
    session = (kw.get("env") or {}).get("CLAUDE_CODE_SESSION_ID")
    with open(os.path.join(flags, "argv.json"), "w") as f: json.dump(argv, f)
    if os.path.exists(os.path.join(flags, session + ".err")):
        return subprocess.CompletedProcess(argv, 2, "", "approval find: database error")
    if os.path.exists(os.path.join(flags, session + ".ok")):
        return subprocess.CompletedProcess(argv, 0, "brain.Event #4242 2026-12-02T20:00:00.0000000+00:00 %s: IAN-APPROVED-API-USE\n" % session, "")
    return subprocess.CompletedProcess(argv, 1, "no typed approval\n", "")
with patch("subprocess.run", finder):
    sys.argv = [sys.argv[1]]
    runpy.run_path(sys.argv[0], run_name="__main__")
'''

ANGRY = "WHY THE FUCK ARE YOU USING THE API? WE TALKED ABOUT THIS."
OK = "IAN-APPROVED-API-USE for the COO card only, go ahead"

BRIEF_LINE = ("`DirectorBriefGenerator.cs`: ... -> `AskService.AskAsync(new AskRequest(prompt) "
              "{ UserUpn = \"director-brief@kor\" })` -> parse")
GEN_CODE = "var answer = await _ask.AskAsync(new AskRequest(DirectorBriefPrompts.Build(section, facts, claims)), ct);"

CASES = [
    # (session, prompts, tool, tool_input, expect_deny, label)
    ("a1", [ANGRY], "Write", {"file_path": r"C:\VIsual Studio Projects\Operations\docs\codex\CODEX-BD-DIRECTOR-9F.md", "content": BRIEF_LINE},
     True, "a brief that puts a section on AskService (the 9e line)"),
    ("a1", [ANGRY], "Edit", {"file_path": r"C:\VIsual Studio Projects\Operations\Kor.Operations.Mcp\Director\DirectorBriefGenerator.cs", "old_string": "x", "new_string": GEN_CODE},
     True, "generator code calling AskAsync"),
    ("a1", [ANGRY], "Write", {"file_path": r"C:\VIsual Studio Projects\Operations\tools\BdKnowledgeIngest\Program.cs", "content": "var key = cfg[\"AnthropicApiKey\"];"},
     True, "CLI reading an Anthropic key"),
    ("a1", [ANGRY], "PowerShell", {"command": "Invoke-RestMethod -Uri 'http://kor-app01:5500/director-brief/run-now' -Method Post -Headers $hdr"},
     True, "firing run-now (I did this five times)"),
    ("a1", [ANGRY], "Bash", {"command": "curl -s -u user:pw -X POST http://kor-app01:5500/ask -d '{\"question\":\"x\"}'"},
     True, "the /ask smoke"),
    ("a1", [ANGRY], "Bash", {"command": "curl https://api.anthropic.com/v1/messages -H 'x-api-key: k'"},
     True, "a direct API call"),

    # Reads and out-of-scope edits stay open.
    ("a2", [ANGRY], "Bash", {"command": "grep -rn AskService Kor.Operations.Mcp"},
     False, "grep for AskService (a read)"),
    ("a2", [ANGRY], "Bash", {"command": "curl -s http://kor-app01:5500/health"},
     False, "health check"),
    ("a2", [ANGRY], "Write", {"file_path": r"C:\VIsual Studio Projects\Operations\docs\codex\CODEX-BD-DIRECTOR-9F.md", "content": "Export the week's facts and the top claims to a file; Claude writes the five sections in session; `brief import` writes the table. No API anywhere."},
     False, "a brief with the in-session method"),
    ("a2", [ANGRY], "Edit", {"file_path": r"C:\VIsual Studio Projects\Operations\Kor.Operations.Mcp\Ai\AskService.cs", "old_string": "x", "new_string": "// AskService timeout raised"},
     False, "the existing /ask product is out of scope (Ian's call, not precedent)"),
    ("a2", [ANGRY], "Edit", {"file_path": r"C:\VIsual Studio Projects\Operations\Kor.Operations.Mcp\Director\DirectorBriefGenerator.cs", "old_string": "x", "new_string": "public static bool TryParseAnswer(DirectorAnswer answer, ..."},
     False, "Director code without an API marker"),

    # Only Ian's typed token lifts it: a line opening with IAN-APPROVED-API-USE in this session within the hour, from brain.Event.
    ("a3", [ANGRY, OK], "Write", {"file_path": r"C:\VIsual Studio Projects\Operations\docs\codex\CODEX-COO-CARD-10.md", "content": BRIEF_LINE},
     False, "the same brief line after IAN-APPROVED-API-USE"),
    ("a4", ["thanks", "what did rory say?", "any news?"], "Write", {"file_path": r"C:\VIsual Studio Projects\Operations\docs\codex\CODEX-COO-CARD-10.md", "content": BRIEF_LINE},
     True, "no typed approval within the hour (kor finds none)"),
    ("a6", ["ERR"], "Write", {"file_path": r"C:\VIsual Studio Projects\Operations\docs\codex\CODEX-COO-CARD-10.md", "content": BRIEF_LINE},
     True, "kor errors: the lift fails closed"),
    ("a5", [], "PowerShell", {"command": "Invoke-RestMethod -Uri 'http://kor-app01:5500/coo-card/run-now' -Method Post"},
     True, "no prompt record at all still denies"),
]


def record(session, prompts):
    """What the fake kor finds for this session: a typed line opening with the token -> found; 'ERR' -> kor fails."""
    for ext in (".ok", ".err"):
        if os.path.exists(os.path.join(T, session + ext)):
            os.remove(os.path.join(T, session + ext))
    if any(p.startswith("IAN-APPROVED-API-USE") for p in prompts):
        open(os.path.join(T, session + ".ok"), "w").close()
    if "ERR" in prompts:
        open(os.path.join(T, session + ".err"), "w").close()


def run_guard(session, tool, tool_input, kor=None):
    argv = [sys.executable, GUARD] if kor else [sys.executable, "-I", "-c", CHILD, GUARD, T]
    r = subprocess.run(argv, input=json.dumps({"session_id": session, "tool_name": tool, "tool_input": tool_input}),
                       env=dict(os.environ, KOR_EXE=kor or "C:/KOR-Operations/kor/kor.exe"),
                       capture_output=True, text=True, timeout=40)
    if r.returncode != 0:
        return None, "guard crashed: " + r.stderr.strip()[:200]
    out = r.stdout.strip()
    if not out:
        return False, ""
    try:
        d = json.loads(out)
    except Exception:
        return None, "guard emitted non-JSON: " + out[:200]
    hs = d.get("hookSpecificOutput", {})
    return hs.get("permissionDecision") == "deny", hs.get("permissionDecisionReason", "")


def main():
    seeded = set()
    passed = failed = 0
    for session, prompts, tool, tool_input, expect_deny, label in CASES:
        key = (session, len(prompts))
        if key not in seeded:
            record(session, prompts)
            seeded.add(key)
        denied, reason = run_guard(session, tool, tool_input)
        ok = denied is expect_deny
        if ok:
            passed += 1
            print("  PASS  %-6s %s" % ("DENY" if expect_deny else "ALLOW", label))
        else:
            failed += 1
            print("  FAIL  %-6s %s" % ("DENY" if expect_deny else "ALLOW", label))
            print("           got denied=%r reason=%s" % (denied, reason[:200]))
    # LIVE: the real kor.exe, a session that never typed the token: the real reader runs and the lift is refused.
    live = "zz-api-live-" + os.urandom(6).hex()
    denied, reason = run_guard(live, "Write", {"file_path": r"C:\VIsual Studio Projects\Operations\docs\codex\CODEX-COO-CARD-10.md",
                                                "content": BRIEF_LINE}, kor="C:/KOR-Operations/kor/kor.exe")
    if denied is True:
        passed += 1
        print("  PASS  DENY   LIVE kor.exe: no typed approval in brain.Event for a fresh session")
    else:
        failed += 1
        print("  FAIL  DENY   LIVE kor.exe: got denied=%r reason=%s" % (denied, reason[:200]))
    print("\n%d passed, %d failed, %d total" % (passed, failed, len(CASES) + 1))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()

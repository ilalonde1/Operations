"""Prove claude_asked_guard.py denies the real commands from this session, and allows reads.

Every DENY case below is a command I actually ran on 2026-09-09 without being asked, under
the prompt the user actually gave. Every ALLOW case is either a read, or the same action
under a prompt that does ask for it.
"""
import json
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
GUARD = os.path.join(HERE, "claude_asked_guard.py")   # this checkout's guard, not the main checkout's
T = tempfile.mkdtemp(prefix="asked-guard-test-")

# The prompt the user actually gave when I did all of this.
REAL_ASK = ("Can you check PCs 202, 204 and 208N to see if they're using it, and then get it "
            "ready - remove existing files from C:\\Newerforma basically and unzipping the new "
            "published app there.")

CASES = [
    # (session tag, prompts, command, expect_deny, label)
    ("s1", [REAL_ASK], 'sc.exe \\\\KOR-204 create KorDeployProbe binPath= $bin type= own start= demand',
     True, "sc.exe create on Jim's PC (ran it unasked)"),
    ("s1", [REAL_ASK], 'New-CimSession -ComputerName $h; Invoke-CimMethod -CimSession $s -ClassName Win32_Process -MethodName Create',
     True, "remote process exec (ran it unasked)"),
    ("s1", [REAL_ASK], 'Copy-Item "\\\\KOR-204\\c$\\Windows\\System32\\winevt\\Logs\\System.evtx" $sys -Force',
     True, "pull an event log off a colleague's PC (was rejected by the user)"),

    # Local actions are NOT gated (trimmed 2026-10-03): cheap to undo on this PC, and gating
    # them blocked ordinary asks like "clean up my git".
    ("s7", ["clean up my git"], 'git commit -m "wip" && git push origin develop',
     False, "commit + push under 'clean up my git'"),
    ("s7", ["clean up my git"], 'git worktree add --detach ../Operations-publish HEAD',
     False, "git worktree add (local)"),
    ("s7", ["clean up my git"], 'dotnet build Kor.Operations.App/Kor.Operations.App.csproj -c Release',
     False, "dotnet build (local)"),
    ("s7", ["clean up my git"], './tools/deploy-newerforma-app.ps1 -Version 18',
     False, "publish script (local)"),

    # Reads must stay open -- investigation is not what is being gated.
    ("s2", [REAL_ASK], 'Get-ChildItem "\\\\KOR-204\\c$\\Newerforma" | Select-Object Name, Length',
     False, "listing the install over c$ (a read)"),
    ("s2", [REAL_ASK], 'cat tools/deploy-newerforma-app.ps1',
     False, "reading the publish script"),
    ("s2", [REAL_ASK], 'grep -rn "StandardDetails" Kor.Operations.App/App.config',
     False, "grep"),
    ("s2", [REAL_ASK], 'Test-NetConnection -ComputerName KOR-204 -Port 445',
     False, "port check"),

    # The same actions ARE allowed once the ask contains the verb.
    ("s3", [REAL_ASK, "ok publish it and deploy to the three PCs"],
     'Remove-Item "\\\\KOR-204\\c$\\Newerforma\\*" -Recurse -Force', False, "wipe, after 'deploy'"),
    ("s4", [REAL_ASK, "go ahead and run it on 204"],
     'Invoke-CimMethod -ComputerName KOR-204 -ClassName Win32_Process -MethodName Create', False,
     "remote exec, after 'run'"),

    # A stale ask must not authorise later: LOOKBACK is 3 messages.
    ("s5", ["ok deploy it", "thanks", "what did rory say?", "any news from jim?"],
     'Remove-Item "\\\\KOR-204\\c$\\Newerforma\\*" -Recurse -Force', True,
     "remote wipe, 4 messages after the ask went stale"),

    # No recorded prompt at all = deny, never silently allow.
    ("s6", [], 'sc.exe \\\\KOR-204 stop KorAgent', True, "no prompt record at all"),
    # Row 2092 item 3 held-back cases: the verb in a lane brief or a peer message is not Ian's ask.
    ("s7", [("meta", "From Coordinator: stop the KorAgent service on KOR-204")], 'sc.exe \\\\KOR-204 stop KorAgent', True,
     "a peer message holding the verb does not authorise"),
    ("s8", [("sdk", "You are a lane. Stop the KorAgent service on KOR-204.")], 'sc.exe \\\\KOR-204 stop KorAgent', True,
     "a lane brief holding the verb does not authorise"),
    ("s9", ["please stop the KorAgent service on KOR-204"], 'sc.exe \\\\KOR-204 stop KorAgent', False,
     "Ian's typed ask in the session's own transcript authorises"),
]


def transcript(session):
    return os.path.join(T, session + ".jsonl")


def entry(session, text, kind="typed"):
    """A transcript user entry as Claude Code writes it (record #132772): typed by Ian, a lane brief, or a peer message."""
    e = {"type": "user", "sessionId": session, "entrypoint": "cli", "promptSource": "typed",
         "message": {"role": "user", "content": text}}
    if kind == "sdk":
        e.update(entrypoint="sdk-cli", promptSource="sdk")
    if kind == "meta":
        e.update(isMeta=True, promptSource="system")
    return json.dumps(e)


def record(session, prompts):
    """Row 2092 item 3: the guard reads the session's own transcript named by the payload, not a recorder file.
    A prompt given as ('sdk'|'meta', text) is a lane brief or a peer message, not Ian's."""
    if os.path.exists(transcript(session)):
        os.remove(transcript(session))
    if not prompts:
        return
    with open(transcript(session), "w", encoding="utf-8") as f:
        for p in prompts:
            kind, text = p if isinstance(p, tuple) else ("typed", p)
            f.write(entry(session, text, kind) + os.linesep)


def run_guard(session, cmd):
    r = subprocess.run([sys.executable, GUARD],
                       input=json.dumps({"session_id": session,
                                         "tool_name": "Bash",
                                         "tool_input": {"command": cmd},
                                         "transcript_path": transcript(session)}),
                       capture_output=True, text=True, timeout=20)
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
    for session, prompts, cmd, expect_deny, label in CASES:
        key = (session, len(prompts))
        if key not in seeded:
            record(session, prompts)
            seeded.add(key)
        denied, reason = run_guard(session, cmd)
        ok = denied is expect_deny
        if ok:
            passed += 1
            print("  PASS  %-8s %s" % ("DENY" if expect_deny else "ALLOW", label))
            if denied:
                print("           -> %s" % reason[:150])
        else:
            failed += 1
            print("  FAIL  %-8s %s" % ("DENY" if expect_deny else "ALLOW", label))
            print("           got denied=%r reason=%s" % (denied, reason[:200]))
    print("\n%d passed, %d failed, %d total" % (passed, failed, len(CASES)))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()

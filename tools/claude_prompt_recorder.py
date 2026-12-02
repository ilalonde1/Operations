"""UserPromptSubmit hook, now INERT (row 2092 item 3, 2 Dec 2026).

It used to append each user message to a per-session file in the machine's temp folder, the memory that
claude_asked_guard.py, claude_api_guard.py and DrafterPythonGuard read their lifts from. That was state on one PC
(Ian, 11 Nov: "IN THE CODE AND DB"). Those readers now take Ian's typed words from brain.Event (`kor approval find`)
or from the session's own transcript named by the hook payload, so nothing reads this record any more.

It stays registered in the enrolled repos' .claude/settings.json (28 registrations): removing a hook is a settings
change, not this job. It reads its stdin so the hook pipe closes cleanly, writes nothing and prints nothing.

stdin  : the UserPromptSubmit payload
stdout : nothing
"""
import sys


def main():
    try:
        sys.stdin.read()
    except Exception:
        pass


if __name__ == "__main__":
    main()

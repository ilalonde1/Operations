"""Run SQL against KorOpportunitiesDb using the app's own connection string.

Windows auth on this account cannot open the database; the service login in
KOR_OPPORTUNITIES_OPPORTUNITIESDB can. Parses that env var rather than holding
a second copy of the credentials anywhere.

Usage:  python oq.py -i <file.sql>
        python oq.py -q "SELECT 1"
        python oq.py --wide -q "SELECT ..."       unlimited column width (-y 0 -Y 0), for long text
        python oq.py --dry-run-argv -q "SELECT 1" print the argv it would run, and prove no password is in it

This is the ONE connection-string parser for the SQL helpers: oqwide.py is a shim that runs this file with --wide
(row 2449, 29 Nov 2026 - it used to carry its own copy of the parser, which had already drifted: no OQ_ENV).
"""
import os
import subprocess
import sys

# OQ_ENV names another connection-string variable to read the same way, e.g.
# OQ_ENV=KOR_FILESYNC_KORTRANSMITTALSDB for KorTransmittals, which the opportunities login cannot open (27 Nov).
DEFAULT_CONN_VAR = "KOR_OPPORTUNITIES_OPPORTUNITIESDB"


def connection():
    """(server, database, user, pwd) from the variable OQ_ENV names (default KOR_OPPORTUNITIES_OPPORTUNITIESDB)."""
    conn_var = os.environ.get("OQ_ENV") or DEFAULT_CONN_VAR
    raw = os.environ.get(conn_var, "")
    if not raw:
        print(f"{conn_var} is not set", file=sys.stderr)
        sys.exit(2)

    parts = {}
    pending_pwd = None
    for seg in raw.split(";"):
        if "=" not in seg:
            continue
        k, v = seg.split("=", 1)
        key = k.strip().lower()
        if key == "":
            # The password key arrives with an empty name in this variable.
            pending_pwd = v
        else:
            parts[key] = v

    server = parts.get("server") or parts.get("data source")
    database = parts.get("database") or parts.get("initial catalog")
    user = parts.get("uid") or parts.get("user id")
    pwd = parts.get("pwd") or parts.get("password") or pending_pwd

    if not (server and database and user and pwd):
        print("connection string is missing server/database/uid/pwd", file=sys.stderr)
        sys.exit(2)
    return server, database, user, pwd


def main(argv, wide=False):
    args = list(argv)
    wide = wide or "--wide" in args
    dry = "--dry-run-argv" in args
    args = [a for a in args if a not in ("--wide", "--dry-run-argv")]
    server, database, user, pwd = connection()

    # the password goes to sqlcmd through SQLCMDPASSWORD, never -P: a command line is readable by any process lister
    # (NetworkOps' wedge check showed it, 2026-10-28 01:57)
    cmd = ["sqlcmd", "-S", server, "-d", database, "-U", user, "-b"]
    # wide: -y 0 -Y 0 (unlimited variable/fixed column width). sqlcmd refuses -y/-Y together with -W, so the two
    # layouts are exclusive; wide also drops -s/-w exactly as oqwide.py always ran.
    cmd += ["-y", "0", "-Y", "0"] if wide else ["-W", "-s", "|", "-w", "400"]
    cmd += ["-l", "15", "-t", "120"]   # login 15 s, query 120 s: a VPN stall is an error, never a hang
    # sqlcmd -q runs the query and then STAYS OPEN reading stdin; -Q runs it and exits. Every caller here means "run
    # and exit", so -q is passed as -Q and stdin is closed: four background oq.py calls (10-25, 10-26 x2, 10-28 00:34)
    # sat idle for hours holding KOR-APP01:1433 because their stdin never closed - the silent-hang class, found by
    # NetworkOps' lister
    # sqlcmd on Windows misreads C:/... file paths. Normalize only -i/-o values, never query text;
    # keep relative paths relative and existing backslashes intact.
    for index, arg in enumerate(args):
        if index and args[index - 1] in ("-i", "-o"):
            cmd.append(arg.replace("/", "\\"))
        else:
            cmd.append("-Q" if arg == "-q" else arg)
    if dry:
        # proof that the child's argv holds no password: argv as it would run, plus the NAME of the variable that
        # carries it
        print("argv:", cmd)
        print("password passed in child env var: SQLCMDPASSWORD")
        print("password in argv:", any(pwd in x for x in cmd))
        return 0
    r = subprocess.run(cmd, env=dict(os.environ, SQLCMDPASSWORD=pwd), stdin=subprocess.DEVNULL)
    return r.returncode


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

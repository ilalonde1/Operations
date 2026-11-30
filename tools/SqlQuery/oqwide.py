"""oq.py with unlimited column width (sqlcmd -y 0 -Y 0), for long text.

A shim: the connection-string parsing, OQ_ENV, the timeouts, -q as -Q with stdin closed, the password in
SQLCMDPASSWORD (never argv) and --dry-run-argv all live in oq.py, once (row 2449, 29 Nov 2026). The name stays
because guards, docs and habits use it. Same as: python oq.py --wide ...

Usage:  python oqwide.py -i <file.sql>
        python oqwide.py -q "SELECT ..."
        python oqwide.py --dry-run-argv -q "SELECT 1"
"""
import importlib.util
import os
import sys

# loaded by path, not `import oq`: under python -I the script's own folder is not on sys.path
_spec = importlib.util.spec_from_file_location("oq", os.path.join(os.path.dirname(os.path.abspath(__file__)), "oq.py"))
oq = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(oq)

if __name__ == "__main__":
    sys.exit(oq.main(sys.argv[1:], wide=True))

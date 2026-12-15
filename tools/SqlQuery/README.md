# SqlQuery — the session's SQL helpers

`oq.py` runs a query or a `.sql` file against KorOpportunitiesDb through `sqlcmd`, using the app's own
connection string from the `KOR_OPPORTUNITIES_OPPORTUNITIESDB` environment variable. No credential is
stored here. `OQ_ENV=<VAR>` reads another connection-string variable the same way (e.g.
`OQ_ENV=KOR_FILESYNC_KORTRANSMITTALSDB` for KorTransmittals).

`oq.py` holds the one connection-string parser. `--wide` gives unlimited column width (`-y 0 -Y 0`
instead of `-W`, which sqlcmd refuses together), for long text; `--dry-run-argv` prints the argv it would
run and shows the password is not in it (it goes in `SQLCMDPASSWORD`). `oqwide.py` is a shim for
`oq.py --wide`, kept by name because guards, docs and habits use it.

    python -I tools/SqlQuery/oq.py -q "SELECT 1"
    python -I tools/SqlQuery/oq.py -i C:/path/to/file.sql
    python -I tools/SqlQuery/oqwide.py -q "SELECT ..."        # same as oq.py --wide

Both pass `-l 15 -t 120` (login 15 s, query 120 s), so a VPN stall is an error, never a hang. That is
what the Office brain.Check rows #7398 (Bash) and #7399 (PowerShell), run by `kor enforce`, rely on
(lesson #154297; the rule was rule 6 of the deleted `claude_bash_guard.py`): a raw `sqlcmd` without
`-t` is denied; these helpers are allowed.

`sqlcmd` defaults `QUOTED_IDENTIFIER` OFF. Any script that writes to a table with a filtered index
(IntelPerson has one) must start with `SET QUOTED_IDENTIFIER ON;`.

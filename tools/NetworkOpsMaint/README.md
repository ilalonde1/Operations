# NetworkOps server maintenance scripts (27 Oct 2026 window)

Moved from operations-e6's session scratchpad so nothing that matters lives only there. Each script's header says
where it runs and what it changes. Run scripts on servers through NetworkOps (`netops run --script <file> --hosts
<bare name>`), never over raw WinRM/DCOM.

| File | What |
|---|---|
| sa-read.ps1 | Read-only SQL as sa (DPAPI cred file decrypted in memory, never printed); refuses any write verb |
| sa-shrink-emaillog.ps1 | The one-off KorEmailIndex log shrink (done 27 Oct 17:11, board row 36) |
| app01-stage-cu.ps1 | Downloads + verifies a SQL CU from the Update Catalog on APP01 (CU27 staged 27 Oct) |
| RUNBOOK-SQL2022-CU27-APP01.md | The CU runbook Ian ran from |
| app01-restart.ps1 | Restarts APP01 via a one-off SYSTEM task 60 s out (NetworkOps lives on APP01) |
| app01-readback.ps1 / fs01-readback.ps1 / dc01-readback.ps1 / dc01-kb.ps1 | Read-only checks after a server restart |
| bk01-jobs-now.ps1 | Read-only: every Veeam job's enabled/running state on BK01 |
| bk01-copy-job-history.ps1 | Read-only on BK01: the off-site copy jobs, good and failed runs, whether the provider answers, and the log lines under the last connection error (15 Dec, action 12906) |
| mcp-call.ps1 | HTTP JSON-RPC to APP01 /mcp with `netops token`, cert pinned |
| bank-cards.ps1 / accept-cards.ps1 | Bank and accept NetworkOps knowledge cards through the service's own API |
| cards-*.json / card-shrink-*.json | The cards banked 27 Oct (cards 14-33) |
| fs01-wrapped-exe-census.ps1 | Read-only on FS01: zip-wrapped executables in Library\03 Programs, top vs nested per product folder (28 Oct, action 11530) |
| make-remote-unwrap.ps1 | Builds a netops-run copy of tools\Expand-WrappedExecutables.ps1 with its parameters fixed in and `exit` turned into `return` (a script that exits publishes no result) |
| make-fs01-unwrap-task.ps1 | From that copy, builds a launcher (a one-off SYSTEM task under E:\IT\netops-unwrap\<stamp>, for runs longer than netops' 90 s) and a status reader (shared read of result.txt; unregisters the task once done.txt exists). Used 28 Oct: 1,271 nested installer exes restored on FS01 (actions 11553, 11724-11726) |
| app01-after-restart.ps1 | Run after ANY APP01 restart: starts SQL's automatic helper services that are stopped, and recycles JoeBrain / IanBrain / VentureBrain, which stay on HTTP 500.30 when they start before SQL has opened the databases (15 Dec, action 12883) |
| iis-breach-check.ps1 | Read-only on an IIS server: event-log and live-process signs that an IIS / ASP.NET attack succeeded; its header says what it cannot see (15 Dec, APP01 and RDS01, actions 12870-12871) |
| app01-backup-default-to-d.ps1 | One-off, done 15 Dec (action 12886): SQL's default backup folder to D:\SqlBackups; prints the old value |
| app01-joebrain-backup-folder.ps1 | One-off, done 15 Dec (action 12891): D:\SqlBackups\JoeBrain with Modify for the site's pool, the kept backups moved in, a rollback copy of the site |
| find-lost-file.ps1 | Read-only on a PC: a deleted or moved file by last folder, name pattern, Recycle Bin records and shadow copies |
| find-mail-archives.ps1 / start-mail-archive-search.ps1 | Read-only: every .pst / .olm on a machine's fixed disks; the second runs detached, for a server too big for one netops run |
| pst-search-in-user-session.ps1 / pst-search-status.ps1 / pst-search-cleanup.ps1 | Search COPIES of old .pst files through the signed-in user's own Outlook, read its state, then remove only what it made (14 Dec, KOR-202) |
| open-pst-in-user-session.ps1 / pst-diagnose.ps1 / outlook-com-health.ps1 | When Outlook will not open a .pst or answer automation: open it as a double-click does, name hidden prompts, time three trivial calls |

Evidence and decisions live in KorStandards `oversight` (board rows 30-46, Mistake 69) and NetworkOps.KnowledgeCards.

# Source tables for the Inspections report (27 Nov 2026)

The report is `docs/KOR-Inspections-Bookings-vs-Deltek-2026-11-27-v7-web.pdf`. These two tables are the figures it was written from, read on 27 Nov 2026. The same counts are now produced by the app: KOR Operations > PM Tools > Inspections.

Sources, all read-only:
- **Bookings**: the inspection booking site's database (KorInspections, table Bookings). Status not Cancelled, by Pacific date, up to 27 Nov 2026.
- **Days charged**: Deltek timesheets (tkDetail), labour code 40, not rejected, hours above zero. One per project per date.
- **Reports issued**: the monthly lists `Move_Reports_Audit_<MM-yyyy>.csv` in `\\KOR-FS01\Projects\Reporting\Number Of Reports`. One row per report PDF, dated by the date in its file name.

Projects are matched on the first five digits of the project number.

## inspections-bookings-vs-deltek.csv
One row per project with any booking or inspection time from 9 Feb 2026 to 27 Nov 2026.

| Column | Meaning |
| --- | --- |
| bk_app, bk_jun | bookings from 9 Feb 2026 / from 1 Jun 2026, to 27 Nov |
| dk_days_app, dk_days_jun | Deltek days charged over the same two ranges |
| dk_lines_app, dk_lines_jun | Deltek timesheet lines with hours, same ranges |
| dk_hrs_app, dk_hrs_jun | Deltek inspection hours, same ranges |
| bk_future | bookings dated after 27 Nov |
| dk_lines_all_asapp | every Deltek inspection line since 2019, counted the way the old "# Insp" column did (zero-hour and future lines included) |
| gap_days_app, gap_days_jun | bookings minus days charged |

The row `TEST-` is the booking site's test project (25 bookings); the report leaves it out.

## inspections-three-way-jun-oct.csv
One row per project, 1 Jun to 31 Oct 2026: bookings, deltek_visit_days (days charged), reports, report_days (distinct dates with a report).

These reports counts include two non-PDF files (a .heic and a .jpg), so their total is 947. The report and the app count PDFs only, which gives 945.

The 25 same-day repeat bookings quoted in the report are bookings since 1 June that share a project and date with another booking (1,117 bookings on 1,092 project-days). The tables don't hold that figure directly.

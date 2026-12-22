# Financials adversarial round 1, 21 Dec 2026 (row 10464, #158115)

Code tested: 2b78a111. Reviewers: A = hostile accountant (done), P = sceptical partner (done), B = breaker (see below). Checked = by the lead in the raw Deltek copy.
Raw evidence is in the lead's scratchpad\evidence. One fix batch follows; then round 2 with fresh reviewers.

| # | From | Severity | Fault | Right | Fix |
|---|---|---|---|---|---|
| 1 | A, checked | WRONG | All-orgs GL net income and the Net Income tile count US profit twice: account 4500 is the dividend from KOR's own US company (US side in 2450) | Tile 1,220,725 to 845,532; GL All orgs Dec 25-Nov 26 801,547 to 414,955 | Leave 4500 out of All-orgs figures, shown as its own named line; CAD view keeps it |
| 2 | A and P, checked | WRONG | Sub Cost: apDetail.Amount is already CAD and US jobs are multiplied by 1.36 again; rebilled consultants count twice; client refunds (2005.01, 14 rows, 62,253) count as cost; labelled "subconsultant" but mostly legal and travel | Active 700,755 to 638,164 by the ledger; 30996-01 41,434 to 1,966 | Supplier cost from the ledgers' expense accounts in the job's currency; label "Supplier costs" |
| 3 | A | WRONG | Executive Revenue (Earned) and Unbilled gap: Deltek Revenue = Billed on 46,017 of 46,025 rows | No earned figure exists | Take both off the Executive Summary and trends; correct /ask and dictionary texts |
| 4 | A and P | WRONG | Partner YoY: December has 5 invoice lines, so all of 2025 is compared | Firm -1,085,037 to -688,116; Jim -53,641, Markulin -266,257, Conor -24,438; Rory Up; streaks blank | Compare through the last COMPLETE month, and say which |
| 5 | A | MISLEADS | Net Income tile's 12 months include the unfinished month | | 12 complete months, stated |
| 6 | A | MISLEADS | Liquidity caption "typically settle within 30-60 days": 71% of AR is over 60 days | | State the real share; name the doubtful-accounts allowance 1,284,466 |
| 7 | P | WRONG | Overview grid and project detail show USD jobs with a plain dollar sign (28 active jobs); grid adds to 31.64M, header 32.94M | | CAD everywhere, as Workload Meeting and Analytics |
| 8 | P | WRONG | Fee band read before overage: 60058-24 billed 181,297 but is in "0-25K"; 18 of 792 window jobs | | Band on Total Fee; report every grade that moves |
| 9 | P | WRONG | Analytics timeline "Fee Billed" shows earned, not invoices (54 active jobs) | 31113-02 14,675 to 10,000 | Use the invoices |
| 10 | P | MISLEADS | PM Estimation counts unspent hours on running jobs as error; the "estimate" is a fee formula | Omar 64 to about 71 on closed jobs only | IAN TO RULE |
| 11 | P | MISLEADS | PM dollars per hour credits fees never billed | Markulin 337 to 188 | IAN TO RULE (staff grades already use billed) |
| 12 | P | MISLEADS | "Margin" has opposite signs on Overview and Analytics for 71 of 368 jobs | | One definition (labour, suppliers, overhead) or a different name in Analytics |
| 13 | P | MISLEADS | Grade summary says "jobs earn about the typical rate": that is the person's estimated effect; 5 of 9 are more than 10% off | | Say what the figure is |
| 14 | P | MISLEADS | Partner Financials includes internal STAFF and PRTNR recharges (Daler Singh); credits every year to today's principal without saying so | | Client jobs only; state the attribution |
| 15 | P | MINOR | Billable % 82% and 68% on two screens; "running low (-693 left)" when 37% over; "Billed 0% past the fixed fee" | | Wording |
| 16 | A | MINOR | Net Service Revenue includes about 45,700 of reimbursables; 1.36 against about 1.43 in late 2026 timesheets | | State it |

Held up: Total Fee on 781 of 781 active jobs; billed to date; GL P&L by account; partner billings 324 of 324 months; client receivables 154 of 154; receivables 12,163 of 12,229 invoices since 2019 (66, net 86,499, open in the ledger only: for Daler).
Not reached: 11 of the 14 proof items; moved-job dates (Deltek does not keep them).

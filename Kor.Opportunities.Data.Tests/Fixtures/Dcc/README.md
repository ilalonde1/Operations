# DCC source fixtures — retrieved 2026-12-05

`manifest.json` records the URL, retrieval date (2026-12-05), project number, title, original download SHA-256 and current fragment SHA-256 for 151 postings from all seven pages of https://www.merx.com/dcc/solicitations/open-bids. The original posting hashes are unchanged from Round 1.

Round 3 reduces each posting to the complete description and the field containers consumed by the parser: title, project type, locations, closing date and contacts. Text uses the parser's whitespace/paragraph normalization; irrelevant markup and amendment badges are removed. A differential check compared every `LiveDetailResult` property before/after trimming on all 151 postings, including the entire description and contacts. Listings retain the 151 row titles, project numbers and closing dates consumed by the listing tests, in minimal table containers. Downloads originally used Python's standard HTTP client with a browser User-Agent; no login or AI service was used.

The seven listing pages had no entries in Round 1's manifest. Their added entries explicitly mark the original download hash as unknown, retain a SHA-256 of the pre-trim saved fragment, and identify the URL as reconstructed. A fragment hash is not evidence of the original HTTP page. No new download was made in Round 3.

The Winnipeg Base Program posting repeats its description body in the source. Both copies remain as an edge case; a test pins the repeated heading. Contact names, emails and phones in these fixtures come from public MERX postings.

The 250,000-character target cannot accommodate this complete-description corpus: before trimming, the 151 descriptions alone contain 946,715 plain-text characters. Full descriptions preserve the whole-corpus security checks and the repeated Winnipeg body. The Round 3 response records the measured folder totals (HTML, manifest and this README; binary PDF excluded).

The saved population contains 38 titles with both construction and Source List/QRT, rather than the brief's 37. Tests cover all 38 and separately preserve direct consultant source lists such as APN_ER26BD. The public listing count is not a measurement of the live database's population or status.

`Recently_Awarded_Contracts-20261205.pdf` is the original PDF downloaded from the “Recently Awarded Contracts” link on https://www.dcc-cdc.gc.ca/industry/contract-activity:

https://dccmft.dcc-cdc.gc.ca/?u=contracts_public&p=public&path=/Recently_Awarded_Contracts.pdf

It has five pages and 117 contract-number rows, dated November 5 through December 4, 2026. Contract 87514 has no published award amount or contractor; those cells remain empty. Three locations continue on the following page. Page 1 and page 3 were rendered and inspected during implementation. Tests pin counts, stable contract keys, representative cells, missing values and page continuations, and reject stale downloads. They do not certify a future changed PDF layout or a live database import.

The parser tests also inject missing regions, alternative estimate formats and explicit security levels into saved posting text to exercise fallback and refusal rules without fabricated “real” fixtures.

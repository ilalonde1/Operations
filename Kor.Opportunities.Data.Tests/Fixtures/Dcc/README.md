# DCC source fixtures — retrieved 2026-12-05

This offline corpus contains 151 posting fragments, seven listing fragments and one five-page award PDF. `manifest.json` inventories all 159 artifacts. Use its `fixture` field to locate a file: project numbers contain spaces, punctuation and underscores and are not safe filename templates. No pages were refetched for the December 6 review.

Posting fragments retain the complete normalized description and the parser's field containers: title, project type where present, locations, closing date and public contacts. Markup is trimmed, so these are not original HTTP pages. The manifest preserves previously recorded download hashes and separately pins current fragment bytes with `fixtureSha256`. The original HTML downloads are absent; their recorded hashes cannot be independently verified here.

The seven listing entries have reconstructed URLs and no recorded original-download hash. `preTrimSha256` describes a previously saved fragment, not the original HTTP response. The current hash proves only that the saved artifact has not changed since it was hashed. The 151 listing rows include 38 construction Source List/QRT titles; this is not a live database count.

The existing PDF is saved as `Recently_Awarded_Contracts-20261205.pdf`. Its recorded source is the Recently Awarded Contracts link on https://www.dcc-cdc.gc.ca/industry/contract-activity, targeting https://dccmft.dcc-cdc.gc.ca/?u=contracts_public&p=public&path=/Recently_Awarded_Contracts.pdf. No download-time hash was recorded for it. The manifest's current-file hash pins the retained bytes without independently proving they match the original download. The PDF has 117 contract rows dated November 5 through December 4, 2026; missing award values and three locations continued across page boundaries are retained.

Captured quirks are retained, with `captureNote` annotations on the affected manifest entries:

- Winnipeg's full notice body is repeated twice, verbatim within the normalized saved description.
- Shilo is in Manitoba but its closing field says ABT. Tests preserve the published Mountain clock rather than inferring a timezone from the province.
- APN_OR26SLPA names Stephen Recoskie; its structured email is PCO@dcc-cdc.gc.ca, whereas the body gives Sarah.lemay@dcc-cdc.gc.ca. Tests prefer structured contacts without claiming that names and emails identify the same person.
- APN_NP26TSS_88283, AR26SLME_88213 and KN27SL01 lack Project Type; some postings also lack Job Location. APN_RPOP033__84735 supplies Location through Location 4. Missing fields and uneven filenames, including double underscores, are intentional retained input.
- Source-list closings in 2028–2029 coexist with preferred response dates in 2025. APN closings are notice expiries, not bid deadlines or the preferred response date. CH250006_CN84607 retains its standalone period.
- PROG2627VR's title/location name Valcartier while its body heading says Montreal. Site inference must not replace structured location with that heading. PROG2627BA and PROG2627SN say NPP in Project Type but explicitly identify advance procurement notices in their titles.
- TT200006_85462 contains TT200002_85462 in the description. Both identifiers are retained without guessing which the publisher intended.

These are facts about the saved captures. With the original HTML absent, this review cannot independently distinguish a publisher quirk from a capture artifact. Parser tests exercise these inputs as they stand.

`DccFixtureProvenanceTests` checks the complete inventory and current hashes, captured quirks, APN detection and structured-contact precedence. `DccDecisionFieldsTests` covers decisions, all saved security statements, regional budgets, missing regions and synthetic full-page script/style contamination. `DccAwardsScraperTests` checks PDF rows, amounts, continuations and freshness. These are offline checks; they do not certify live MERX behavior, authentication, future PDF layouts, or database import.

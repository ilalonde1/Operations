# Orion Construction dossier, version 4: claims ledger

Every factual statement in `KOR-Dossier-Orion-Construction-2026-11-30-v4-web.pdf`, with the source it was read
from on 30 November 2026 and a verdict. Verdicts: **V** verified at the source by the lead; **V2** verified by a
fact-check helper who fetched the page and quoted it; **A** single-source (Apollo, a LinkedIn-derived database);
**S** said to us by a person; **OPEN** not verifiable from here. Board row 8959.

How the KOR-side numbers were produced: Deltek through the `DELTEK_VP` linked server (`PR`, `LD`, `LedgerAR`,
`ClendorProjectAssoc`, `Contacts`); filed email from `KorEmailIndex.dbo.Emails` where the sender, To or Cc carries
`orionconstruction.ca`. An "email" is a distinct (sender, sent time, subject, To, Cc); the index holds 616 files for
461 such emails because one message is often filed by more than one person. Invoiced = `LedgerAR` rows of
`TransType = 'IN'` on revenue accounts (4xxx), before tax.

## Corrections to version 1

| Version 1 said | Correct | How found |
|---|---|---|
| 616 filed emails | 461 emails (616 filed copies) | distinct count |
| Jeremy Paquin on 514 emails | 357 | address counted once per email, not once per To/Cc occurrence |
| Aiden Virani 331, Cameron Archer 321, Josh Udell 59, Joshua Gaglardi 5 | 220, 216, 62, 3 | same |
| Jason Stuart sent 39 | 27 | same |
| "this dossier did not search" for modular work | Rory Beirne leads KOR's modular jobs (31017-02, 31166, 31142, 31029) | Deltek `PR.Name/LongName LIKE '%Modular%'` |
| Two contacts with Orion | Three: also 70059-01, June 2024, an Orion estimator pricing | email body search for "Orion Construction" with no Orion address |
| Nanak Foods 330,000 sq ft | 297,000 on Orion's page; 330,000 in BC Business | both pages |
| Recycle BC "ground broken 19 November" | 19 Nov is the release date; "construction is officially underway" | recyclebc.ca |
| Astria: "Orion builds every one of them" | Astria says "integrated partnership with Orion Construction" | astriaproperties.com/aboutus |
| Cade Barr 400,000 sq ft | 406,061 on the project page | orionconstruction.ca |
| "Orion has never paid us" | never invoiced in Deltek (no Orion client job) | Deltek |
| Riverport "Lot 1 keeps the cinema" | "retention of the existing multi-unit commercial building" | staff report p.48 |
| Permit status "not checked after June 2026" | still "Pending Final" / "Council" on 2 Nov 2026; absent from council minutes 13 Jul to 9 Nov | city list, minutes |

## KOR's own record

| Claim | Source | Verdict |
|---|---|---|
| 31165-01, 7883 199 St, Langley: client Edgar Development, PM Jason Stuart, fee $65,000, active | Deltek PR | V |
| 31165: 703.5 hours, first 14 Jan 2025, last 13 Oct 2026 | Deltek LD | V |
| 31165: $49,460.29 invoiced, last 31 Oct 2026 | LedgerAR IN on 4001/4003/4220 | V |
| Orion Construction associated with 31165-01; architect Keystone | ClendorProjectAssoc | V |
| 70063-01 TELUS Regent, 2212 W 10th Ave: client TELUS c/o Ledcor Property Investments, PM John Markulin, fee $40,000, active | Deltek PR | V |
| 70063: 186 hours, first 31 Jul 2025, last 26 Oct 2026; $28,800.00 invoiced, last 30 Sep 2026 | LD, LedgerAR | V |
| 70063 is the Marstrand Ave permit (BP-2025-03233, contractor Orion Commercial Construction) | filed mail on 70063 names Marstrand Ave (6 Nov and 30 Oct 2026); permit row in KorOpportunitiesDb | V |
| 461 emails, 5 Jun 2023 to 24 Nov 2026: 367 Langley (from 5 Nov 2024), 92 TELUS (from 14 May 2026), 2 Chloe 2023 | KorEmailIndex | V |
| Last Langley email 28 Oct 2026 ("Re-IFC Coordination"); last TELUS 24 Nov 2026 ("Telus Regent Meeting") | KorEmailIndex | V |
| John Markulin answered on the secant guide wall (Jul 2026) and the revised shotcrete mix (29 Oct 2026) | KorEmailIndex subjects and senders | V |
| 25 Mar 2025: Edgar (Parker Forch) wrote that the Township of Langley instructed a full pause; Joshua Gaglardi copied | email body | V |
| 70059-01, 4949 Byrne Rd, Burnaby: client Christopher Bozyk Architects, PM Markulin, inactive; 6 emails 11-17 Jun 2024 forwarding an RFI from Orion estimator Fernando Caramelo; none later | Deltek PR, KorEmailIndex | V |
| 30692-06 "Orion Lawsuit" is The Orion, Pitt Meadows; CRM 894 is Bucci's Fleetwood Orion | Deltek PR long name; CrmEngagements, Deltek 31043 | V |
| Per-person email counts: Paquin 357, Virani 220, Archer 216, Udell 62, Baloc 26, Gaglardi 3; Smith, Bangma, Halstead, Theron 0 | KorEmailIndex | V |
| Jason Stuart sent 27; Lindsay Finnigan on the same job | KorEmailIndex | V |
| Jeremy Paquin is in Deltek contacts under Orion Construction | Deltek Contacts | V |
| Jeremy Paquin's title "Senior Manager, Development" | Deltek Contacts; Apollo agrees; the city file says "Development Manager" | V |
| The two shared jobs carry 459 of the 461 emails (367 + 92), 5 Nov 2024 to 24 Nov 2026 | KorEmailIndex | V |
| The BD brain holds 20 current people and 11 projects for Orion; 9 are in the dossier table, 11 are not | read-back of migrations 386 and 387 | V |
| Modular: 31017-02 Langford Central "Modular Construction Above L4", Evantra, Rory Beirne, 608.5 h, $146,200, last time 26 Aug 2024 | Deltek | V |
| Modular: 31166 3584 East Blvd (316.5 h, last 13 Nov 2026), 31142 3663 W 48th Ave, 31029 Saanich prefabricated homes; client Emerge Modular; PM Rory Beirne | Deltek | V |
| No Deltek job is both modular and a hotel | 19 jobs named modular read; none a hotel | V |
| Northland: 60058 Sutton Place Winnipeg 3,202.5 h since 2017, last 9 Nov 2026; 60062 Sandman Revelstoke 1,684 h, last 13 Nov 2026; PM John Bryson | Deltek | V |
| 60061 Bridgeport Phase 3 Hotel 2, 9451-9551 Bridgeport Rd, Richmond; PM Omar Alcazar Pastrana; 1,590.5 h since 2018, last 12 Nov 2026 | Deltek | V |
| Keystone Architecture recorded as architect on 12 KOR projects | ClendorProjectAssoc, role Architect, distinct 5-digit jobs | V |
| The three Riverport directors, Cedar Coast and Astria are not in Deltek contacts or clients | Deltek Contacts, Clendor | V |
| John Markulin: "so far they seem fine"; John Bryson has not met Joshua Gaglardi | email of 30 Nov 2026 | S |
| Orion asked about a warehouse and a modular hotel in Richmond | Rory Beirne's email of 30 Nov 2026 | S |

## Riverport

| Claim | Source | Verdict |
|---|---|---|
| Applicant Orion Construction for 14111 Entertainment Blvd. Investments Ltd.; directors Rajeev Nijjar, Bhupinder Nijjar, Jagraj Sandhu | Richmond DPP package 24 Jun 2026, p.48 | V |
| Orion Commercial Construction Ltd. is Owner's Representative and Construction Manager; contact Jeremy Paquin, Development Manager | same, p.60 | V |
| Three lots; Lot 2 two-storey, 33 units, largely tilt-up, rooftop parking; Lot 3 six-storey hotel, 124 rooms, EIFS with brick at grade | same, pp.48, 52, 53 | V |
| 5.09 hectares; currently a movie theatre | Richmond DPP agenda 15 Jul 2026, p.10 | V |
| "Structural design is underway by a professional engineer" | package p.64 | V |
| Upgrades to the private sanitary system must be complete before a building permit | package p.50 | V |
| Architect Ruchir Dhall, Architecture Panel Inc.; firm in White Rock | package p.62; architecturepanel.com | V, V2 |
| RZ 24-012103 and DP 24-012108 accepted 12 Apr 2024 | city list of current applications, 2 Nov 2026 | V2 |
| Bylaw 10693 second and third readings 17 Nov 2025, three councillors opposed | hearing minutes; package p.48 | V2, V |
| Panel supported the permit 24 Jun 2026 | panel minutes | V |
| On 2 Nov 2026 the rezoning is "Pending Final" and the permit at "Council"; not in council minutes 13 Jul to 9 Nov 2026 | city list; minutes | V2 |
| Orion has three entries on the city list: this RZ, this DP, and a rezoning at 8800 Odlin Cr for two two-storey buildings | city list, text read by the lead | V |
| Hotel brand, operator, structure, modular supplier, the engineer already engaged | not in the package | OPEN |

## The company and its people

| Claim | Source | Verdict |
|---|---|---|
| Orion Commercial Construction Ltd., incorporated 25 Jul 2018, BN 742287717; "Orion Construction" is its registered trade name | BC registry fields in KorOpportunitiesDb | V |
| Offices: 105-19923 80A Ave, Langley; 101-834 McCallum Rd, Langford; Island office opened 2025 | orionconstruction.ca contact and timeline | V2 |
| $1.4B backlog, revenue to pass $200M in 2025, 50 to 80 staff; uncle Bob Gaglardi founded Northland; Northland then Integrated Construction; Astria a sister company | BC Business, 25 Oct 2024 | V2 |
| BIV fastest-growing list 2023-2025 | Orion's own page only | V2 |
| Astria: David Basche President, Joshua Gaglardi Principal, Michael Chang VP Finance, Luiza Lima Director Marketing; same address as Orion; "integrated partnership" | astriaproperties.com | V2 |
| Titles: Gaglardi President; Halstead Senior VP Construction; Smith VP Development; Archer VP Strategic Partnerships; Chang VP Finance | orionconstruction.ca/team | V2 |
| Emails for Gaglardi, Smith, Archer, Paquin, Theron: Hunter "valid"; Bangma, Halstead: Apollo "verified"; Virani, Udell: our filed mail | Hunter 30 Nov; Apollo 30 Nov; KorEmailIndex | V |
| Bangma: Pre-construction Manager since May 2020, Bird 2003-2020; Smith at Orion since Sep 2018; Archer promoted Oct 2026, earlier Chandos and Fusion; Theron since Apr 2022; Udell since Nov 2023 | Apollo | A |
| Aiden Virani: Director, Multifamily Construction | Apollo, match confidence low | A |
| Bangma was Business Development Manager at Bird 2013-2020; Smith was Manager, Preconstruction at Orion 2018-2021 | Apollo | A |
| Coastal Heights client is "Cedar Coast & Pure Industrial" | Orion project page | V2 |
| Astria Hollywood is complete | Tilt-Up Concrete Association profile of the finished building; BC Business (Oct 2024) "just about to finish" | V2 |
| TELUS Regent is in Kitsilano | City of Vancouver permit BP-2025-03233, neighbourhood field | V |
| Skechers Coastal Heights 428,000 sq ft; Nanak 297,000 (Orion) / 330,000 (BC Business) | Orion pages; BC Business | V2 |
| Recycle BC, 9336 River Rd, Delta, 145,000 sq ft, Orion construction partner, underway; ACSI Surrey 48,000 sq ft; Cade Barr Mission 406,061 sq ft, Cedar Coast | recyclebc.ca; Orion pages | V2 |

## Engineers and buildings

| Claim | Source | Verdict |
|---|---|---|
| Weiler Smith Bowers is the engineer on Coastal Heights DC; the profile names Orion | tilt-up.org 6437 | V |
| Weiler Smith Bowers on Campbell Heights Industrial Centre V and One95; Orion named in each description | tilt-up.org 6728, 6727 | V2 |
| Krahn Engineering on Astria Hollywood, Kelowna, 32,000 sq ft, built to lease to Canada Post | tilt-up.org 6731 (V); Orion page (V2) | V, V2 |
| Aura: 870 McCallum Rd, Langford; 84 units, six storeys, wood frame, two levels underground; opened 25 Jun 2026; client Cedar Coast Capital | Goldstream Gazette; Orion page; address from a rental listing | V2 |
| Impera: Langford, 131 units, six storeys, wood frame; work continuing | Orion page and home page | V2 |
| Amadeus: 156 Tranquille Rd, Kamloops; 98 units; concrete podium and five wood storeys; grand opening week of 11 Jun 2026, move-ins from 1 Jul | Radio NL; Orion page | V2 |
| No engineer named on Orion's pages for Aura, Impera, Amadeus; none found elsewhere | pages read; searches listed in the research report | V2 (absence: these searches only) |

## Not checked, and why

- Liens, lawsuits, WorkSafeBC orders: a US-only web search found none; CanLII, the court registry and the WorkSafeBC
  penalty list were not reachable. This is not a clean result.
- Council minutes of 23 Nov 2026 (not posted) and anything later.
- Whether Orion's ownership has any tie to Northland.

## Version 3: the six items version 2 listed as not verified (board row 8988)

| Item | What was read on 30 Nov 2026 | Result |
|---|---|---|
| That Riverport is the project Orion means | Richmond list of current applications (3 Orion entries, one with a hotel); tenant compliance search, counts only (`Orion-to-KOR-20261130-161806`): mail with an orionconstruction.ca address since 30 Sep in jmarkulin 97, jstuart 44, lfinnigan 20, rbeirne 0; Rory's mailbox 0 from Astria or the architect, 0 naming Riverport / Entertainment Blvd / 14111; `M:\Project Opportunities` Pending 40, Submitted 415, Rejected 695 folders, no Orion pursuit | Not in any KOR record. The request reached Rory off email. A question for Orion. |
| That the hotel is modular; its brand, operator and structure | Rezoning report 15 Aug 2025 (Planning Committee package 3 Sep 2025, pp.8-58); permit report 1 Jun 2026 (DPP package pp.47-70); applicant's project brief (DPP minutes Schedule 1, pp.3-5); drawing text in both DPP packages; press searches (Richmond News, Storeys, Daily Hive, RENX) | Not stated anywhere. "Holiday Inn" on the drawings (p.83) labels the existing building to the north. Hotel is 6,760 m2, 124 rooms, covenant against kitchens and stratification, built with Lot 2. |
| The engineer already engaged | Drawing cover sheet, DPP package p.70: architect, developer (Orion, contact Braden Smith), civil Centras Engineering, geotechnical GeoPacific Consultants, landscape AMR Systems, arborist Greenwood Tree | No structural engineer listed in any city document. |
| Titles and histories resting on Apollo alone | Own email signatures in KorEmailIndex: Udell "Project Manager" 40 of 40; Paquin "Senior Manager, Development" 16 of 20; Virani "Director, Multifamily Construction" 2 of 2; Baloc "Site Superintendent" 17 of 17; Kandola "Project Coordinator" 10 of 10; Teller "General Superintendent" 3 of 3. Virani also Castanet Kamloops 14 Jun 2026 and Orion team page (Wayback 10 Jan 2026). Bangma: Orion post "our Pre-Construction Manager", Surrey lobbyist registry 2021. Smith: Surrey land-use minutes 1 Oct 2018 (Integrated Construction), Surrey lobbyist registry 2 Jul 2019 (Orion), Orion team page Jan 2026 (Director, Development). Archer: ReNew Canada 28 Oct 2025 and team page Jan 2026 (Director of Sales and Marketing) | Titles confirmed. Removed from the dossier because no second source was found: Bangma at Bird Construction, Archer at Chandos and Fusion, Udell's start date, Theron's start date, Smith "since September 2018". Theron's title rests on Hunter and Apollo. |
| Council action after 9 Nov 2026 | Council minutes 13 Jul to 9 Nov 2026; council agenda 23 Nov 2026; DPP agenda 25 Nov; Planning agenda 8 Dec; hearing 16 Nov; DP report condition (p.55) that the bylaw be adopted first | Bylaw 10693 not adopted and DP 24-012108 not issued in any posted document. First reading was 8 Sep 2025. |
| Liens, lawsuits, WorkSafeBC orders | bccourts.ca judgment search, both courts, six queries, with a control that returned 137; news searches | No published BC Supreme Court or Court of Appeal judgment names Orion Commercial Construction, Orion Construction or Astria Properties; no news of a lien, lawsuit, stop-work order or incident. WorkSafeBC penalty summaries, Court Services Online and CanLII each require a CAPTCHA and were not searched by this session. |

## Version 4: court and safety record (searched by Ian Lalonde at a browser, 30 Nov 2026)

Court Services Online, civil search by organisation "Orion Commercial Construction": 10 of 10 results, read from
`Screenshot 2026-11-30 170953.png`. The list gives parties, court, file number and dates; it does not give the nature of
any claim. Not searched under the trade name "Orion Construction" or for Astria Properties.

| File | Court | Opened | Last updated | Style of cause | Orion's side |
|---|---|---|---|---|---|
| 90201 | Provincial Small Claims, Surrey | 12 Jul 2023 | 24 Jul 2023 | Seaforth Systems Ltd. v Orion Commercial Construction Ltd. | Defendant |
| 244361 | Supreme Civil, Vancouver | 28 Jun 2024 | 12 Jul 2024 | not listed | not shown |
| 257329 | Supreme Civil, New Westminster | 1 Apr 2025 | 26 Jan 2026 | Dhami, Jaswinder v Orion Commercial Construction Ltd. | Defendant |
| 254321 | Supreme Civil, Vancouver | 9 Jun 2025 | 9 Dec 2025 | Orion Commercial Construction Ltd. v Lodam Construction Ltd. | Plaintiff |
| 255444 | Supreme Civil, Vancouver | 21 Jul 2025 | 26 Mar 2026 | Orion Commercial Construction Ltd. v NCSS Holdings Ltd. | Plaintiff |
| 255533 | Supreme Civil, Vancouver | 23 Jul 2025 | 23 Jun 2026 | Orion Commercial Construction Ltd. v Maddalozzo, Brittany | Plaintiff |
| 264333 | Supreme Civil, Vancouver | 10 Jun 2026 | 17 Nov 2026 | Orion Commercial Construction Ltd. v Rooted Properties Ltd. | Plaintiff |
| 267824 | Supreme Civil, Vancouver | 21 Oct 2026 | 21 Oct 2026 | Orion Commercial Construction Ltd. v South Street (4 Road) Limited Partnership | Plaintiff |
| 268369 | Supreme Civil, Vancouver | 9 Nov 2026 | 9 Nov 2026 | Herman, Samuel v City of Vancouver | A party; side not shown |
| 268781 | Supreme Civil, Vancouver | 23 Nov 2026 | 23 Nov 2026 | 1563861 B.C. Ltd. v Orion Commercial Construction Ltd. | Defendant |

- WorkSafeBC penalty summaries, Company "Orion": nothing found (Ian Lalonde, 30 Nov 2026).
- South Street Development Group is a KOR client in Deltek with 3 jobs, all dormant (30592-01, 30618-01, 30639-01). That
  "South Street (4 Road) Limited Partnership" is the same group is a name match only.
- Lodam, NCSS Holdings, Rooted Properties, Seaforth Systems, 1563861 B.C. Ltd. and Maddalozzo: not in Deltek clients or the
  BD brain (searched by name 30 Nov 2026).
- CanLII: not searched (CAPTCHA to automated and scripted browsers alike).

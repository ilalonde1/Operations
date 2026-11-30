# Event synopsis - the brief every helper gets

The working brief for writing up a recorded conference or webinar, one section per session, for
`build-event-synopsis.ps1` (beside this file). It was used as written for the Defence Infrastructure
Industry Days, day 2 (10 Nov 2026); the two finished synopses in `docs/` are the model:
`KOR-Defence-Infrastructure-Industry-Days-Synopsis-2026-11-09.html` and `...-2026-11-10.html`.
Copy it into the work folder, fill in the job and the sources, and point each helper at it.

How the work is split: one helper DRAFTS a session from its transcript and slides; a different
helper REVIEWS that draft against the same sources and fixes it; the lead writes the hero, the
overview with its "Where KOR should look first" box, and the footer last, from the checked
sections; a helper then LOOKS at every page of the built PDF and cross-checks the overview
against the body. On 30 Nov the reviews changed something in 7 of 7 sections.

## The job
(Say who recorded what and when, who reads the synopsis, and what they want from it.)
The reader is KOR's BD team and partners: they want what was SAID that a structural consultant
can act on - named projects, sites, sizes, dollar figures, dates, procurement routes, who to talk
to, and direct quotes that carry the message. Not a narrative of the event.

## Sources (all local; read them WHOLE, never a sample)
- Transcripts, one paragraph per minute, "[hh:mm] text" (`tools/transcribe_recordings.py`, then
  `tools/regroup_transcript.py`). Machine transcripts: names, acronyms and numbers can be misheard;
  French comes through as French or as garbled English.
- Slide decks as text (`pdftotext -layout`), with the PDFs beside them: a helper Reads the PDF pages
  as images for any table, map or chart, because the text extraction scrambles columns.
- The agenda, for session titles, order and language.
- A finished section to match.

## Rules (Ian's, binding)
1. ACCURATE. Every figure, name, date, site and quote must be in the transcript or a slide. Never
   fill a gap with what is likely. If the transcript is unclear, write "(as heard)" or leave the
   item out. Where a slide and the speech differ, give the spoken figure and the slide's in brackets.
2. ENGLISH ONLY. Leave French out. Where a speaker says something of substance only in French,
   give it in English and say the passage was in French. Never quote French.
3. Quotes are verbatim from the transcript (light punctuation only; &hellip; for cuts).
4. Names "as heard": use the slide or agenda spelling when one exists; otherwise the transcript's,
   and say so. A garbled name is kept as heard; add "(probably X)" only where the transcript's own
   context makes X evident, never on how it sounds. No gendered pronoun the transcript does not give.
5. A transcript has no speaker labels. Attribute an answer to a person only where the moderator
   names them or they refer to themselves; otherwise "a panelist".
6. Every bullet or group of bullets carries the recording time it came from, as (0:21) or
   (0:21&ndash;0:24) - hours:minutes in that recording.
7. Nothing is stated as a commitment or a requirement that was an intention, a wish or an opinion.
8. Plain, direct English. No filler. Lead each bullet with the bolded fact.
9. A star (⭐) marks only a dated, near-term opportunity for a structural consultant.
10. Say plainly what a session did NOT cover (no dates, no dollar figures, a topic the reader would
    expect) - after searching the whole transcript for it, and naming the search words in the reply.

## HTML rules
- Write ONLY a `<section id="sN"> ... </section>` fragment, 4-space indented. No html, head, style.
- Elements and classes: p.kicker ("Session N &middot; Panel &middot; recording R, 0:05&ndash;1:10"),
  h2, p.lede, a speaker or panel paragraph with <strong>, div.box.box--tip with p.box__label
  "▲ In one line", h3, ul.plain > li, div.box.box--screen with p.box__label "▸ ...".
- HTML entities for punctuation and accented letters (&mdash; &ndash; &ldquo; &rdquo; &rsquo;
  &hellip; &middot; &sup2; &amp; &eacute;). Dollar amounts as "$22 billion" or "$635M".
- No markdown anywhere in the HTML.
- Length follows substance: about 450-950 words a session; a short keynote needs far less than a
  panel dense with projects. A reviewer cuts padding before facts.

## Reviewers
You are checking someone else's section against the sources. Read the WHOLE transcript range and
the slides. Check every figure, name, date, quote and attribution - not a sample - and fix the file
in place. Reply with: each change (before -> after, with the source words), anything still
uncertain, and "CONFIRMED n of m".

## The final look
Render every page (`pdftoppm -r 80 -png`) and read every image: the cover block flush to the top
with all its text visible, no heading stranded at a page foot, no split box, no cut text, no raw
entity. Then read the PDF's own text (`pdftotext`) and check every figure in the cover, overview
and box against the body, and the footer's session list against the kickers. A re-rendered PDF is
checked from its own text, never from the HTML.

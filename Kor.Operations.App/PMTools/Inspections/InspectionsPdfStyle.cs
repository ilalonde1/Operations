#nullable enable
namespace Kor.Operations.PMTools.Inspections
{
    /// <summary>
    /// The style of the Inspections PDF. Block 1 is the BdDocTemplate style block (tools/BdDocTemplate,
    /// README step 1: copied verbatim, not restyled). Block 2 is the page-specific rules of the design
    /// target, docs/KOR-Inspections-Bookings-vs-Deltek-2026-11-27-v7.html (its BdDocTemplate style block), copied verbatim from it.
    /// </summary>
    internal static class InspectionsPdfStyle
    {
        public const string Template = """
  :root {
    --ground: #FBFAF9;
    --surface: #FFFFFF;
    --surface-2: #F4F2F0;
    --ink: #1C2530;
    --ink-soft: #55636F;
    --ink-faint: #8A97A2;
    --line: #E5E4E1;
    --line-strong: #D3D2CE;
    --slate: #3F5364;
    --slate-deep: #2C3A47;
    --accent: #FF5B35;
    --accent-ink: #C6360F;
    --good: #1E7D3A;   --good-bg: #E7F3EB;
    --warn: #A9741A;   --warn-bg: #FBF1DE;
    --crit: #C0392B;   --crit-bg: #FBE9E7;
    --blue: #3E7CB1;   --blue-bg: #E8F0F7;
    --shadow: 0 1px 2px rgba(28,37,48,.06), 0 8px 24px rgba(28,37,48,.05);
    --radius: 10px;
    --maxread: 44rem;
    --sans: "Segoe UI", system-ui, -apple-system, "Helvetica Neue", Arial, sans-serif;
    --mono: "Cascadia Code", Consolas, "SF Mono", ui-monospace, Menlo, monospace;
  }
  @media (prefers-color-scheme: dark) {
    :root {
      --ground: #13171C;
      --surface: #1A2027;
      --surface-2: #212A33;
      --ink: #E9ECEF;
      --ink-soft: #A6B2BC;
      --ink-faint: #6E7C87;
      --line: #29323B;
      --line-strong: #38434E;
      --slate: #7E97AC;
      --slate-deep: #C4D3DF;
      --accent: #FF7150;
      --accent-ink: #FF9276;
      --good: #6BD08A;   --good-bg: #16281C;
      --warn: #E3B25A;   --warn-bg: #2C2413;
      --crit: #F0938A;   --crit-bg: #2E1815;
      --blue: #7FB1D9;   --blue-bg: #14212C;
      --shadow: 0 1px 2px rgba(0,0,0,.4), 0 10px 30px rgba(0,0,0,.35);
    }
  }
  :root[data-theme="light"] {
    --ground: #FBFAF9; --surface: #FFFFFF; --surface-2: #F4F2F0;
    --ink: #1C2530; --ink-soft: #55636F; --ink-faint: #8A97A2;
    --line: #E5E4E1; --line-strong: #D3D2CE; --slate: #3F5364; --slate-deep: #2C3A47;
    --accent: #FF5B35; --accent-ink: #C6360F;
    --good: #1E7D3A; --good-bg: #E7F3EB; --warn: #A9741A; --warn-bg: #FBF1DE;
    --crit: #C0392B; --crit-bg: #FBE9E7; --blue: #3E7CB1; --blue-bg: #E8F0F7;
    --shadow: 0 1px 2px rgba(28,37,48,.06), 0 8px 24px rgba(28,37,48,.05);
  }
  :root[data-theme="dark"] {
    --ground: #13171C; --surface: #1A2027; --surface-2: #212A33;
    --ink: #E9ECEF; --ink-soft: #A6B2BC; --ink-faint: #6E7C87;
    --line: #29323B; --line-strong: #38434E; --slate: #7E97AC; --slate-deep: #C4D3DF;
    --accent: #FF7150; --accent-ink: #FF9276;
    --good: #6BD08A; --good-bg: #16281C; --warn: #E3B25A; --warn-bg: #2C2413;
    --crit: #F0938A; --crit-bg: #2E1815; --blue: #7FB1D9; --blue-bg: #14212C;
    --shadow: 0 1px 2px rgba(0,0,0,.4), 0 10px 30px rgba(0,0,0,.35);
  }

  * { box-sizing: border-box; }
  html { scroll-behavior: smooth; }
  @media (prefers-reduced-motion: reduce) { html { scroll-behavior: auto; } }
  body {
    margin: 0; background: var(--ground); color: var(--ink);
    font-family: var(--sans); font-size: 17px; line-height: 1.68;
    -webkit-font-smoothing: antialiased; text-rendering: optimizeLegibility;
  }

  /* ---------- Hero ---------- */
  .hero {
    background:
      radial-gradient(120% 140% at 88% -20%, rgba(255,91,53,.20), transparent 55%),
      linear-gradient(180deg, var(--slate-deep), var(--slate));
    color: #EAF0F5; padding: clamp(2.4rem, 6vw, 4.2rem) 1.5rem clamp(2rem, 5vw, 3.4rem);
    border-bottom: 3px solid var(--accent);
  }
  .hero__wrap { max-width: 62rem; margin: 0 auto; }
  .hero__eyebrow {
    font-family: var(--mono); font-size: .72rem; letter-spacing: .22em;
    text-transform: uppercase; color: #FFB59F; margin: 0 0 .9rem;
  }
  .hero h1 {
    font-size: clamp(2rem, 5.2vw, 3.35rem); line-height: 1.05; margin: 0 0 .8rem;
    font-weight: 700; letter-spacing: -.02em; text-wrap: balance; color: #FFFFFF;
  }
  .hero__lede {
    font-size: clamp(1.05rem, 2.2vw, 1.3rem); max-width: 34rem; margin: 0;
    color: #CBD8E2; line-height: 1.5;
  }
  .hero__meta {
    margin-top: 1.6rem; display: flex; flex-wrap: wrap; gap: .5rem .7rem;
    font-family: var(--mono); font-size: .74rem; color: #9FB3C4;
  }
  .hero__meta span { background: rgba(255,255,255,.07); border: 1px solid rgba(255,255,255,.12);
    padding: .28rem .6rem; border-radius: 999px; }
  /* Bold text inside the hero, on the dark ground. Without this it inherits the
     accent colour and prints as dim amber on navy — barely legible, and the
     emphasised words are usually the numbers the page exists to carry. Lives
     OUTSIDE @media print on purpose so screen and print agree. Documented in
     this directory's CLAUDE.md; it had gone missing from the style block and
     was caught by looking at a rendered PDF page on 2026-09-04. */
  .hero strong, .hero b { color: #FFFFFF; font-weight: 700; }

  /* ---------- Shell ---------- */
  .shell { max-width: 62rem; margin: 0 auto; padding: 0 1.5rem;
    display: grid; grid-template-columns: 15rem minmax(0, 1fr); gap: 2.6rem; }
  @media (max-width: 940px) { .shell { grid-template-columns: 1fr; gap: 0; } }

  /* ---------- Table of contents ---------- */
  .toc { position: sticky; top: 0; align-self: start; max-height: 100vh; overflow-y: auto;
    padding: 2.2rem 0; }
  @media (max-width: 940px) { .toc { position: static; max-height: none; padding: 1.4rem 0 0; } }
  .toc__title { font-family: var(--mono); font-size: .68rem; letter-spacing: .2em;
    text-transform: uppercase; color: var(--ink-faint); margin: 0 0 .8rem; }
  .toc ol { list-style: none; margin: 0; padding: 0; counter-reset: toc; }
  .toc li { margin: 0; }
  .toc a { display: flex; gap: .6rem; align-items: baseline; text-decoration: none;
    color: var(--ink-soft); padding: .32rem 0; font-size: .93rem; line-height: 1.3;
    border-left: 2px solid transparent; padding-left: .7rem; transition: color .15s, border-color .15s; }
  .toc a::before { counter-increment: toc; content: counter(toc, decimal-leading-zero);
    font-family: var(--mono); font-size: .7rem; color: var(--ink-faint); }
  .toc a:hover { color: var(--accent-ink); }
  .toc a:focus-visible { outline: 2px solid var(--accent); outline-offset: 3px; border-radius: 3px; }

  /* ---------- Content ---------- */
  main { padding: 2.2rem 0 5rem; min-width: 0; }
  section { scroll-margin-top: 1.2rem; padding: 2.2rem 0; border-top: 1px solid var(--line); }
  section:first-of-type { border-top: 0; padding-top: 1.4rem; }
  .kicker { font-family: var(--mono); font-size: .72rem; letter-spacing: .16em;
    text-transform: uppercase; color: var(--accent-ink); margin: 0 0 .5rem; font-weight: 600; }
  h2 { font-size: clamp(1.45rem, 3.4vw, 1.95rem); line-height: 1.15; margin: 0 0 .9rem;
    letter-spacing: -.015em; font-weight: 700; text-wrap: balance; }
  h3 { font-size: 1.14rem; margin: 1.8rem 0 .5rem; font-weight: 650; letter-spacing: -.01em; }
  p { max-width: var(--maxread); margin: 0 0 1rem; }
  .lede { font-size: 1.12rem; color: var(--ink-soft); max-width: var(--maxread); }
  strong { font-weight: 650; color: var(--ink); }
  a.inline { color: var(--accent-ink); text-decoration: underline; text-underline-offset: 2px;
    text-decoration-thickness: 1px; }

  ul.plain { max-width: var(--maxread); margin: 0 0 1rem; padding-left: 0; list-style: none; }
  ul.plain li { position: relative; padding-left: 1.5rem; margin: 0 0 .55rem; }
  ul.plain li::before { content: ""; position: absolute; left: .25rem; top: .62em;
    width: .42rem; height: .42rem; border-radius: 2px; background: var(--accent); transform: rotate(45deg); }

  /* keycap + click chips */
  kbd { font-family: var(--mono); font-size: .82em; background: var(--surface);
    border: 1px solid var(--line-strong); border-bottom-width: 2px; border-radius: 6px;
    padding: .08em .5em; color: var(--ink); box-shadow: 0 1px 0 rgba(0,0,0,.04); white-space: nowrap; }
  .btn { font-family: var(--mono); font-size: .82em; background: var(--slate); color: #fff;
    border-radius: 6px; padding: .12em .55em; white-space: nowrap; }
  :root[data-theme="dark"] .btn, .btn { }
  @media (prefers-color-scheme: dark) { .btn { color: #0f141a; background: var(--slate); } }
  :root[data-theme="dark"] .btn { color: #0f141a; }
  :root[data-theme="light"] .btn { color: #fff; }
  .path { font-family: var(--mono); font-size: .84em; color: var(--ink-soft); white-space: nowrap; }
  .path b { color: var(--accent-ink); font-weight: 600; }

  /* status pills that mirror the app */
  .pill { display: inline-flex; align-items: center; gap: .35em; font-family: var(--mono);
    font-size: .72rem; font-weight: 600; padding: .18em .6em; border-radius: 999px; color: #fff;
    letter-spacing: .01em; vertical-align: middle; }
  .pill--won { background: #228B22; } .pill--sub { background: #E5A800; }
  .pill--draft { background: #609BD1; } .pill--lost { background: #808080; }
  .pill--fresh { background: #228B22; } .pill--watch { background: #E5A800; } .pill--cold { background: #C11E1E; }
  .pill--live { background: var(--slate); }

  /* callout boxes */
  .box { border-radius: var(--radius); padding: 1.05rem 1.15rem; margin: 1.2rem 0;
    max-width: var(--maxread); border: 1px solid var(--line); background: var(--surface);
    box-shadow: var(--shadow); }
  .box__label { font-family: var(--mono); font-size: .68rem; letter-spacing: .14em;
    text-transform: uppercase; margin: 0 0 .5rem; font-weight: 700; display: flex; align-items: center; gap: .45rem; }
  .box p, .box ul.plain { margin-bottom: .5rem; }
  .box p:last-child, .box ul.plain:last-child { margin-bottom: 0; }
  .box--screen { border-left: 3px solid var(--slate); background: var(--surface-2); }
  .box--screen .box__label { color: var(--slate); }
  .box--tip { border-left: 3px solid var(--good); background: var(--good-bg); }
  .box--tip .box__label { color: var(--good); }
  .box--dont { border-left: 3px solid var(--crit); background: var(--crit-bg); }
  .box--dont .box__label { color: var(--crit); }
  .box--auto { border-left: 3px solid var(--accent); }
  .box--auto .box__label { color: var(--accent-ink); }

  /* lifecycle sequence */
  .flow { display: grid; grid-template-columns: repeat(3, 1fr); gap: .8rem; margin: 1.4rem 0 .5rem;
    max-width: var(--maxread); }
  @media (max-width: 620px) { .flow { grid-template-columns: 1fr; } }
  .flow__step { background: var(--surface); border: 1px solid var(--line); border-radius: var(--radius);
    padding: 1rem; box-shadow: var(--shadow); }
  .flow__n { font-family: var(--mono); font-size: .72rem; color: #fff; background: var(--accent);
    width: 1.5rem; height: 1.5rem; border-radius: 6px; display: grid; place-items: center; font-weight: 700; }
  .flow__step h4 { margin: .6rem 0 .3rem; font-size: 1rem; }
  .flow__step p { font-size: .9rem; color: var(--ink-soft); margin: 0; }

  /* map grid */
  .map { display: grid; grid-template-columns: repeat(2, 1fr); gap: .55rem .9rem;
    max-width: var(--maxread); margin: 1rem 0; }
  @media (max-width: 620px) { .map { grid-template-columns: 1fr; } }
  .map div { display: flex; gap: .6rem; align-items: baseline; padding: .5rem .2rem;
    border-bottom: 1px solid var(--line); }
  .map dt { font-family: var(--mono); font-size: .82rem; color: var(--accent-ink);
    font-weight: 600; min-width: 6.6rem; }
  .map dd { margin: 0; font-size: .92rem; color: var(--ink-soft); }

  /* cheat table */
  .table-wrap { max-width: var(--maxread); overflow-x: auto; margin: 1rem 0; }
  table { border-collapse: collapse; width: 100%; font-size: .93rem; }
  th, td { text-align: left; padding: .6rem .7rem; border-bottom: 1px solid var(--line); vertical-align: top; }
  th { font-family: var(--mono); font-size: .68rem; letter-spacing: .1em; text-transform: uppercase;
    color: var(--ink-faint); font-weight: 600; }
  td:first-child { font-weight: 600; white-space: nowrap; }

  .chip-row { display: flex; flex-wrap: wrap; gap: .5rem; margin: 1rem 0; }
  footer { border-top: 1px solid var(--line); padding: 1.8rem 0 3rem; color: var(--ink-faint);
    font-size: .86rem; max-width: var(--maxread); }
  footer .path { font-size: .8em; }
  .fade { opacity: 0; transform: translateY(8px); animation: rise .6s ease forwards; }
  @keyframes rise { to { opacity: 1; transform: none; } }
  @media (prefers-reduced-motion: reduce) { .fade { opacity: 1; transform: none; animation: none; } }

  /* ---------- Print / PDF ---------- */
  /* Side margins ZERO so a hero can bleed to the paper edge; top/bottom real so
     pages 2..n never jam (container padding does NOT repeat per page). */
  @page { size: Letter; margin: 11mm 0 13mm; }
  @media print {
    :root {
      /* Force the light palette regardless of viewer theme. */
      --ground:#FBFAF9; --surface:#FFFFFF; --surface-2:#F4F2F0;
      --ink:#1C2530; --ink-soft:#55636F; --ink-faint:#8A97A2;
      --line:#E5E4E1; --line-strong:#D3D2CE; --slate:#3F5364; --slate-deep:#2C3A47;
      --accent:#FF5B35; --accent-ink:#C6360F;
      --good:#1E7D3A; --good-bg:#E7F3EB; --warn:#A9741A; --warn-bg:#FBF1DE;
      --crit:#C0392B; --crit-bg:#FBE9E7; --blue:#3E7CB1; --blue-bg:#E8F0F7;
      --shadow: none;
    }
    /* --maxread is a SCREEN reading measure; left as-is it leaves a dead band
       down the right of every printed page. */
    :root { --maxread: 100%; }
    html { font-size: 16.5px; }
    body { background:#fff; -webkit-print-color-adjust: exact; print-color-adjust: exact; color-scheme: light; }
    .fade { opacity:1 !important; transform:none !important; animation:none !important; }

    .hero { margin: -11mm 0 0; padding: 13mm 13mm 10mm; border-bottom-width: 2px; }
    .hero h1 { font-size: 30pt; }
    .hero__lede { font-size: 12.5pt; color:#D4E0EA; }
    .hero__meta { display:none; }

    /* Single reading column; contents becomes a printed page-1 index. */
    .shell { display:block; max-width: none; padding: 0 13mm; }
    .toc { position: static; max-height: none; padding: 5mm 0 1mm; break-after: auto; }
    .toc a { color: var(--ink-soft) !important; border-left-color: var(--line-strong); }
    main { padding: 6mm 0 0; }
    section:first-of-type { padding-top: 4mm; }

    /* Keep blocks whole across page breaks. */
    h2, h3, h4 { break-after: avoid; }
    section { break-inside: auto; }
    .box, .flow, .flow__step, .chip-row, .map { break-inside: avoid; }
    tr, li { break-inside: avoid; }
    /* Tables MAY break across pages, and their header repeats when they do.
       `break-inside: avoid` on a table taller than a page does not keep it
       whole — the renderer bumps the whole block to the next page and leaves
       the current one two-thirds empty. That cost six wasted pages in the
       Island who's-who v4 (a 15-row door list and a 13-row permit register),
       and it is the same class as the wide-table column loss above: the print
       CSS assumed every block fits on one page. Rows and list items still
       stay whole, which is the part that actually matters to a reader. */
    .table-wrap { break-inside: auto; }
    table { break-inside: auto; }
    thead { display: table-header-group; }
    tfoot { display: table-footer-group; }
    a.inline, .toc a { text-decoration: none; }
    footer { break-inside: avoid; }
  }
""";

        public const string PageSpecific = """
  /* Page-specific layout (README step 1): no table of contents, so the
     reference's two-column TOC grid becomes a single reading column on screen. */
  @media screen { .shell { grid-template-columns: minmax(0, 1fr); max-width: 50rem; } }
  /* Page-specific print density only — no brand changes. This is a briefing
     document read in one sitting, not a handbook, so it prints tighter than
     the reference and keeps the hero key-figures the reference hides. */
  /* Measured 9 Nov 2026 on Edge Skia/PDF m157: the reference's .hero{margin:-11mm 0 0}
     does NOT escape the @page top margin. The hero's top 11mm (its padding) was clipped
     away, leaving a white band above it and the eyebrow jammed against its top edge.
     Page 1 alone gets a zero top margin, so the hero starts at the paper edge; pages
     2..n keep the reference's 11mm. */
  @page :first { margin-top: 0; }
  @media print {
    .hero { margin-top: 0; }
    html { font-size: 12.4px; }
    /* The reference sets body{font-size:17px} in absolute px, so its own
       html{font-size:15px} print rule never reaches the body text. */
    body { font-size: 10.4pt; line-height: 1.48; }
    .hero { padding: 11mm 14mm 8mm; }
    .hero h1 { font-size: 21pt; }
    .hero__lede { font-size: 10.5pt; }
    .hero__meta { display: flex; flex-wrap: wrap; gap: .5rem 1.4rem; font-size: 8.4pt; }
    .shell { padding: 0 14mm; }
    main { padding: 4mm 0 0; }
    section { margin-bottom: 0; }
    h2 { margin-top: 1.1rem; }
    .box { padding: .7rem .9rem; margin: .7rem 0; }
    .table-wrap { margin: .6rem 0; }
    table { font-size: 8.6pt; }
    th { font-size: 7.8pt; }
    .flow__step p { font-size: 8.8pt; }
    /* The reference keeps h2 with what follows but lets the kicker above it
       orphan at a page foot. Bind the kicker to its heading. */
    .kicker { break-after: avoid; }
    footer { margin-top: 1rem; break-before: avoid; }
  }

  /* Page-specific: number columns right-aligned, group and total rows, the chart. */
  table.num td:not(:first-child), table.num th:not(:first-child) { text-align: right; }
  table.num td:first-child { white-space: normal; }
  table.num tr.total td { font-weight: 700; border-top: 2px solid var(--line-strong); }
  table.diff tr.grp td { font-family: var(--mono); font-size: .72rem; letter-spacing: .1em; text-transform: uppercase;
    color: var(--accent-ink); font-weight: 600; padding-top: .9rem; white-space: normal; }
  table.counts td:first-child { width: 20%; }
  .chart { max-width: var(--maxread); margin: .8rem 0; break-inside: avoid; }
  /* Keep the June heading with its chart: measured 27 Nov, the chart otherwise went to page 2 alone. */
  @media print { #why-june { break-inside: avoid; } }
  @media print { table.diff td, table.diff th { padding: .14rem .5rem; } .chart { max-width: 100%; } table.diff tr.grp { break-after: avoid; } #differences > p:first-of-type { break-after: avoid; } }
""";
    }
}

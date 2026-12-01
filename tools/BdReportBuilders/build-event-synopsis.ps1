param(
    [Parameter(Mandatory)][string] $PartsDir,   # folder of HTML fragments, see below
    [Parameter(Mandatory)][string] $Title,      # the page <title>
    [Parameter(Mandatory)][string] $OutBase     # writes <OutBase>.html and <OutBase>-web.pdf
)
$ErrorActionPreference = 'Stop'
# The event synopsis builder (2026-11-30): a conference or webinar written up session by
# session from its recordings. Built for the Defence Infrastructure Industry Days synopses,
# docs/KOR-Defence-Infrastructure-Industry-Days-Synopsis-2026-11-09* and -2026-11-10*.
#   1. tools/transcribe_recordings.py writes a transcript beside each recording;
#   2. tools/regroup_transcript.py turns each into one paragraph per minute;
#   3. the sections are written and checked as event-synopsis-brief.md (beside this) says;
#   4. this script assembles them on the canonical KOR template (tools/BdDocTemplate)
#      and renders via Format-BdWebPdf (headless Edge).
# $PartsDir holds fragments (no <html>, <head> or <style>):
#   hero.html       the <header class="hero"> block
#   overview.html   <section id="overview">
#   s1.html ...     one <section id="sN"> per session, taken in numeric order, no gaps
#   footer.html     the <footer> block
# Example:
#   pwsh -NoProfile -File tools\BdReportBuilders\build-event-synopsis.ps1 -PartsDir C:\work\synopsis `
#        -Title 'Defence Infrastructure Industry Days - Synopsis, Day 2, 10 November 2026' `
#        -OutBase docs\KOR-Defence-Infrastructure-Industry-Days-Synopsis-2026-11-10

$repo = Split-Path (Split-Path $PSScriptRoot)

function Read-Part { param([string] $path)
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing part: $path" }
    [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8).TrimEnd()
}

$tpl = Get-Content (Join-Path $repo 'tools\BdDocTemplate\reference-handbook.html') -Raw
$style = $tpl.Substring($tpl.IndexOf('<style>'), $tpl.IndexOf('</style>') + 8 - $tpl.IndexOf('<style>'))
if ($style -notmatch '\.hero strong, \.hero b \{ color: #FFFFFF') { throw 'Template style lacks the .hero strong rule' }
if ($style -notmatch '@page \{ size: Letter; margin: 11mm 0 13mm; \}') { throw 'Template style lacks the settled @page rule' }

# Page-specific layout and print density only - no brand changes.
$extra = @'
<style>
  /* No table of contents, so the reference's two-column TOC grid becomes a single
     reading column on screen. */
  @media screen { .shell { grid-template-columns: minmax(0, 1fr); max-width: 50rem; } }
  /* A briefing read in one sitting, not a handbook: it prints tighter than the
     reference and keeps the hero key-figures the reference hides. */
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
    /* A session opening (heading, lede, speaker line) stays with the box that follows it. */
    section > .lede, section > .lede + p { break-after: avoid; }
    footer { margin-top: 1rem; break-before: avoid; }
  }
</style>
'@

$sections = @(Get-ChildItem -LiteralPath $PartsDir -Filter 's*.html' |
    Where-Object { $_.BaseName -match '^s\d+$' } |
    Sort-Object { [int]($_.BaseName.Substring(1)) })
if ($sections.Count -eq 0) { throw "No s1.html, s2.html ... in $PartsDir" }
# A gap in the numbering is a missing session, not something to render around.
$want = @(1..$sections.Count | ForEach-Object { "s$_" })
if (Compare-Object $want @($sections.BaseName)) { throw "Section files are not s1..s$($sections.Count) without a gap: $($sections.BaseName -join ', ')" }

$page = @(
    '<!doctype html>'
    '<html lang="en">'
    '<head>'
    '<meta charset="utf-8">'
    '<meta name="viewport" content="width=device-width, initial-scale=1">'
    "<title>$([System.Net.WebUtility]::HtmlEncode($Title))</title>"
    $style
    $extra.TrimEnd()
    '</head>'
    '<body>'
    (Read-Part (Join-Path $PartsDir 'hero.html'))
    '<div class="shell">'
    '  <main>'
    (Read-Part (Join-Path $PartsDir 'overview.html'))
    ($sections | ForEach-Object { Read-Part $_.FullName })
    (Read-Part (Join-Path $PartsDir 'footer.html'))
    '  </main>'
    '</div>'
    '</body>'
    '</html>'
) -join "`n"

$outBaseFull = [System.IO.Path]::GetFullPath($OutBase)
$outHtml = "$outBaseFull.html"
[System.IO.File]::WriteAllText($outHtml, $page + "`n", [System.Text.UTF8Encoding]::new($false))
"HTML: $outHtml ($($sections.Count) sections)"
& (Join-Path $repo 'tools\Format-BdWebPdf.ps1') -Html $outHtml -Pdf "$outBaseFull-web.pdf"

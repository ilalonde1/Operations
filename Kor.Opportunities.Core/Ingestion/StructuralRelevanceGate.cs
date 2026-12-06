#nullable enable
using System;
using System.Text.RegularExpressions;

namespace Kor.Opportunities.Core.Ingestion;

public sealed record RelevanceDecision(bool Keep, string? RejectReason);

public static partial class StructuralRelevanceGate
{
    // v1 relevance vocabulary: tuned to reject clearly non-building intake while
    // keeping ambiguous candidates for downstream scoring/review.
    private static readonly string[] BuildingSignals =
    {
        "building",
        "buildings",
        "construction",
        "construct",
        "renovation",
        "renovate",
        "addition",
        "expansion",
        "retrofit",
        "seismic",
        "structural",
        "structure",
        "facility",
        "school",
        "hospital",
        "health centre",
        "clinic",
        "medical centre",
        "library",
        "museum",
        "theatre",
        "theater",
        "community centre",
        "community center",
        "cultural centre",
        "recreation",
        "rec centre",
        "aquatic",
        "arena",
        "gymnasium",
        "courthouse",
        "fire hall",
        "fire station",
        "police station",
        "campus",
        "university",
        "college",
        "housing",
        "residential",
        "condominium",
        "apartment",
        "mixed-use",
        "institutional",
        "civic",
        "city hall",
        "town hall",
        "daycare",
        "childcare",
        "care home",
        "care centre",
        "care center",
        "care facility",
        "long-term care",
        "seniors housing",
        "assisted living",
        "pavilion",
        "tower",
        "high-rise",
        "highrise",
        "parkade",
        "parking structure",
        "tenant improvement",
        "building envelope",
        "bridge",
        "footbridge",
        "pedestrian bridge",
        "overpass",
        "stadium",
        "grandstand",
        "terminal",
        "hangar",
        "warehouse",
        "service centre",
        "service center",
        "operations centre",
        "operations center",
        "works yard",
        "operations yard",
        "public works yard",
        "transit centre",
        "transit center",
        "transit exchange",
        "bus depot",
        "depot",
        "maintenance facility",
        // Reject-table review 2026-07-01 (opportunities.RelevanceGateRejects):
        "municipal hall",
        "roof replacement",
        "re-roof",
        "reroof",
        "elevator modernization",
        "elevator replacement",
        "elevator upgrade",
        "pre-engineered",
        // Planning-application vocabulary, added 2026-09-03. Everything above is
        // TENDER language ("construction of", "renovation"); municipal
        // development-permit and rezoning applications speak planning instead,
        // and the gate was throwing them away — 42 of Victoria's 146 and 810 of
        // Maple Ridge's 849, including a six-storey hotel, a six-storey 42-unit
        // rental and a heritage building relocation.
        //
        // Every term here was proved on BOTH arms of tools/RelevanceGateDiff
        // before it shipped: zero regressions across the 3,803 kept rows, and
        // examples read by eye on the live planning corpus. Four candidates were
        // KILLED by that harness and are deliberately absent — "retail" (16
        // commodity hits: lottery terminals, shelving, packaging), "restaurant"
        // (golf-clubhouse concession operations), "triplex" (a triplex mower is
        // a golf-course machine) and "office building"/"industrial building"
        // (redundant: "building" already matches). Do not re-add them without
        // re-running that harness.
        "storey",
        "multi-family",
        "multifamily",
        // The hyphenated "mixed-use" is above; it does not match "mixed uses",
        // which is how Maple Ridge writes it on 12 of its rezonings.
        "mixed use",
        "townhouse",
        "townhome",
        "rowhouse",
        "row house",
        "duplex",
        "fourplex",
        "sixplex",
        "houseplex",
        "multiplex",
        "dwelling",
        "garden suite",
        "secondary suite",
        "laneway house",
        "live-work",
        "purpose-built rental",
        "hotel",
        "motel",
        "place of worship",
        // Round 2, 2026-09-04. Planning-scope terms that imply a building
        // without naming one — what was left after the street-address guard
        // stopped "1435 Thurlow Road" rejecting on "road": its actual scope is
        // "height variance, interior setback variance, gross floor area
        // variance", which named no building. Measured on the live planning
        // corpus: 5 gains, 0 regressions across 5,628 kept rows, and the
        // examples include two more named developers on Coquitlam applications.
        // "setback" and "gross floor area" carried the evidence; the rest are
        // the standard BC synonyms of the same measures.
        "setback",
        "gross floor area",
        "floor area ratio",
        "floor space ratio",
        "lot coverage",
        "site coverage",
        "building height",
        // Calgary writes district codes where BC usually writes planning prose.
        // RelevanceGateDiff, 2026-10-08: 232 gains / 400 Calgary rows, no new
        // R-only districts except the deliberate R-CG infill exception; zero
        // reject-title gains and keep losses in the existing source corpus.
        // These use the same word boundaries as the other keep-signals.
        // Bare "DC" FAILED the harness (timber sales and a rec-site operator),
        // so direct control requires planning context. Do not add bare DC or
        // the single-family R-C1/R-C1s/R-C2/R-1s/R-G families.
        "m-cg", "m-c1", "m-c2", "m-g", "m-1", "m-2",
        "m-h1", "m-h2", "m-h3", "m-x1", "m-x2", "h-go",
        "mu-1", "mu-2",
        "i-g", "i-b", "i-e", "i-c", "i-r", "i-o", "i-h",
        "c-n1", "c-n2", "c-c1", "c-c2", "c-cor1", "c-cor2", "c-cor3",
        "c-o", "c-r1", "c-r2", "c-r3",
        "cc-mh", "cc-mhx", "cc-x", "cc-cor", "cc-et", "cc-eir",
        "cc-emu", "cc-epr", "cc-err", "cc-er", "cr20-c20/r20",
        "s-un", "s-spr", "s-cs", "s-r", "s-ci", "s-cri", "s-urp", "s-fud", "s-tuc",
        "accommodate dc", "direct control", "r-cg",
        // French vocabulary — CanadaBuys federal postings can be French-only;
        // accented and unaccented variants both included because upstream
        // encodings vary.
        "bâtiment",
        "batiment",
        "immeuble",
        "école",
        "ecole",
        "hôpital",
        "hopital",
        "logement",
        "agrandissement",
        "charpente",
    };

    private static readonly string[] HardIrrelevantSignals =
    {
        "road",
        "roadway",
        "paving",
        "pavement",
        "asphalt",
        "sidewalk",
        "curb and gutter",
        "guardrail",
        "line painting",
        "pavement marking",
        "crack seal",
        "streetlight",
        "street light",
        "traffic signal",
        "snow removal",
        "snow clearing",
        "street sweeping",
        "water main",
        "watermain",
        "sewer",
        "sanitary",
        "storm sewer",
        "stormwater",
        "culvert",
        "forcemain",
        "pipeline",
        "hydrant",
        "lift station",
        "pump station",
        "irrigation",
        "software",
        "saas",
        "software license",
        "computer hardware",
        "laptop",
        "desktop",
        "network equipment",
        "it services",
        "it support",
        "help desk",
        "helpdesk",
        "telecom",
        "telecommunication",
        "fibre optic",
        "fiber optic",
        "wi-fi",
        "cyber security",
        "cybersecurity",
        "website",
        "web development",
        "application development",
        "erp",
        "janitorial",
        "custodial",
        "cleaning services",
        "housekeeping",
        "landscaping",
        "lawn",
        "grounds maintenance",
        "groundskeeping",
        "arborist",
        "tree pruning",
        "tree removal",
        "pest control",
        "waste collection",
        "garbage",
        "refuse",
        "recycling collection",
        "security guard",
        "security services",
        "catering",
        "food service",
        "uniform",
        "linen",
        "laundry service",
        "supply of",
        "supply and delivery",
        "office supplies",
        "equipment rental",
        "vehicle",
        "vehicles",
        "fleet",
        "fuel",
        "furniture",
        "appliance",
        "printing services",
        "stationery",
        "personal protective",
        "ppe",
        "tires",
        "advertising",
        "translation services",
        "photography",
        "graphic design",
        "legal services",
        "audit services",
        "payroll",
        "insurance services",
        "staffing",
        "temporary labour",
        "recruitment",
    };

    private static readonly string[] AlwaysIrrelevantSignals =
    {
        "mine",
        "mines",
        "mining",
        "open pit",
        "ore",
        "tailings",
        "smelter",
        "smelting",
        // NOT bare "coal": Vancouver's Coal Harbour neighbourhood collides
        // (\bcoal\b killed "Coal Harbour Phase 2 - Construction Manager
        // Pre-Qualification" — a real pursuit). Industrial coal work always
        // arrives with one of these qualifiers.
        "coal mine",
        "coal mining",
        "coal terminal",
        "coal-fired",
        "coal fired",
        "coal handling",
        "coal export",
        "lng",
        "natural gas",
        "gas plant",
        "gas processing",
        "gas transmission",
        "ngl plant",
        "refinery",
        "oil sands",
        "petrochemical",
        "hydroelectric",
        "hydro dam",
        "wind farm",
        "solar farm",
        "power plant",
        "power station",
        "transmission line",
        "substation",
        "wastewater",
        "sewage",
        "water treatment plant",
        "container terminal",
        "marine terminal",
        "port expansion",
        "nickel",
        "copper",
        "gold mine",
        "gold project",
        "porphyry",
        "molybdenum",
        "potash",
        "pulp mill",
        "sawmill",
        "biocoal",
        "biofuel",
        "biocarbon",
        "biomass",
        "aggregate",
        "quarry",
        "gravel pit",
        "lpg",
        "liquefied petroleum",
        "petroleum",
        "energy export",
        "export terminal",
        "export facility",
        "grinding facility",
        "lime project",
        // ── Trade permits, added 2026-09-04 ─────────────────────────────────
        // KOR is a STRUCTURAL engineering firm. A plumbing, tree, chimney or
        // woodstove permit is out of lane no matter how good the building it
        // sits in, so these live in the ALWAYS-irrelevant list, which is checked
        // first and cannot be overridden by a building signal.
        //
        // They have to be here rather than in HardIrrelevant precisely BECAUSE a
        // building signal would override them: Saanich's tracker publishes the
        // full permit spectrum, every trade description reads "... FOR SINGLE
        // FAMILY DWELLING", and "dwelling" had just been added as a building
        // signal earlier the same day. 450 plumbing, tree and fireplace permits
        // were sitting in the opportunity table as a result — a cost the
        // vocabulary harness could not see, because its corpus was tender titles
        // and Saanich did not exist yet.
        //
        // Phrases, not bare words, wherever a bare word would collide: "plumbing
        // permit" must not kill "plumbing and mechanical upgrades to the hospital".
        // ⚠ Bare "fireplace"/"chimney"/"woodstove" was tried first and is WRONG.
        // Checked against the corpus before shipping, it would have killed a
        // Victoria HERITAGE ALTERATION PERMIT for "restoration and rehabilitation"
        // — a KOR lane — a Nanaimo "New construction of single-family dwelling
        // with secondary suite, slab on grade", and three Saanich renovation and
        // addition permits, all of which merely MENTION a fireplace. The permit
        // TYPE is the safe match; an incidental mention is not.
        "plumbing permit",
        "tree permit",
        "boulevard permit",
        "sign permit",
        "fireplace / chimney / woodstove",
    };

    private static readonly string[] ProfessionalSignals =
    {
        "prime consultant",
        "architect",
        "architectural",
        "architectural services",
        "architectural consulting",
        "architectural design",
        "a/e services",
        "a-e services",
        "consulting engineering",
        "engineering consulting",
        "engineering services",
        "engineering consultant",
        "ingénierie",
        "ingenierie",
        "génie-conseil",
        "genie-conseil",
        "design services",
        "design consultant",
        "building design",
        "building envelope",
        "feasibility study",
    };

    /// <summary>
    /// A civic address whose street suffix is also an exclusion term — "645/55
    /// Tyee Road", "1435 Thurlow Road". Between the number and the suffix it
    /// allows one or two ordinary words, and refuses the connectives that would
    /// mean a QUANTITY of road rather than a place ("1200 m of road").
    /// </summary>
    private static readonly Regex StreetAddressRx = new(
        @"\b\d{1,6}[a-z]?(?:\s*[/-]\s*\d{1,6}[a-z]?)?\s+" +
        @"(?!of\b|m\b|km\b|metres\b|meters\b|lineal\b|linear\b|sq\b|square\b)" +
        @"[a-z][a-z'.\-]{1,20}(?:\s+[a-z][a-z'.\-]{1,20})?\s+" +
        @"(?:road|roadway)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex[] HardIrrelevantRegexes = HardIrrelevantSignals
        .Select(signal => new Regex($@"\b{Regex.Escape(signal)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled))
        .ToArray();

    private static readonly Regex[] AlwaysIrrelevantRegexes = AlwaysIrrelevantSignals
        .Select(signal => new Regex($@"\b{Regex.Escape(signal)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled))
        .ToArray();

    // Audit-v2 #14: the keep-lists previously matched raw substrings while the
    // reject-lists used word boundaries — so 'infrastructure' satisfied the
    // building signal 'structure' and 'additional' satisfied 'addition', letting
    // out-of-lane work pass the gate and (on the award path) mint canonical orgs
    // for commodity vendors. Keep-signals are now word-bounded too, with a short
    // morphological suffix (s/es/d/ed/ing) so verb stems keep their coverage
    // ('constructing', 'renovated', 'towers') without substring false-passes.
    private static readonly Regex[] BuildingSignalRegexes = BuildingSignals
        .Select(signal => new Regex($@"\b{Regex.Escape(signal)}(?:s|es|d|ed|ing)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled))
        .ToArray();

    private static readonly Regex[] ProfessionalSignalRegexes = ProfessionalSignals
        .Select(signal => new Regex($@"\b{Regex.Escape(signal)}(?:s|es|d|ed|ing)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled))
        .ToArray();

    public static RelevanceDecision Evaluate(string? title, string? description, string? buyer)
        => Evaluate(title, description, buyer, delta: null);

    /// <summary>
    /// As <see cref="Evaluate(string?, string?, string?)"/>, but scoring a
    /// PROPOSED vocabulary addition alongside the shipped one. Production always
    /// passes null; a non-null <paramref name="delta"/> is the differential arm
    /// of <c>tools/RelevanceGateDiff</c>. A delta can only ever turn a reject
    /// into a keep — it adds keep-signals and never exclusions — which is what
    /// makes the regression side of that diff assertable.
    /// </summary>
    public static RelevanceDecision Evaluate(
        string? title,
        string? description,
        string? buyer,
        RelevanceVocabularyDelta? delta)
    {
        // Deliberately unused (audit-v2 #14 reviewed this): folding the buyer name
        // into the keep-scan would false-pass out-of-lane work from building-sector
        // buyers ("University of X" + "parking lot repaving"). Relevance is judged
        // on what is being procured, not who is buying it.
        _ = buyer;

        var text = $"{title ?? string.Empty} {description ?? string.Empty}".ToLowerInvariant();

        // ── The address collision ───────────────────────────────────────────
        // Exclusion terms match inside STREET NAMES. Victoria applications were
        // rejected for "road" on "645/55 Tyee Road", "1435 Thurlow Road" and
        // "414 Craigflower Road" — one of which was a genuine building job
        // (height, interior setback and gross-floor-area variances). Platform
        // wide that reason holds 432 rows.
        //
        // This is the SECOND instance of a known class, the first being org
        // resolution by substring ("Chard" matched "Richard & Co. Architecture").
        // The class: a keyword test run against a concatenation of fields will
        // match a term that occurs only inside a proper noun and act on it as
        // though it were about the subject.
        //
        // So exclusions are scored against text with address-shaped spans
        // removed, while KEEP signals still see the whole string — an address is
        // evidence of nothing, but removing it must never cost us a keep.
        // Deliberately narrow: only spans that look like "<number> <one or two
        // words> <street-suffix>", and only where that suffix is itself an
        // exclusion term. "resurfacing 1200 m of road" is NOT an address and
        // still excludes, because "of"/"m"/"km" are refused as street names.
        var scopeText = StreetAddressRx.Replace(text, " ");
        var matchedAlwaysIrrelevant = FirstAlwaysIrrelevantMatch(text);
        if (matchedAlwaysIrrelevant is not null)
        {
            return new RelevanceDecision(false, $"out-of-lane: {matchedAlwaysIrrelevant}");
        }

        var hasBuilding = MatchesAny(text, BuildingSignalRegexes)
                          || (delta?.MatchesBuilding(text) ?? false);
        var hasKeep = hasBuilding
                      || MatchesAny(text, ProfessionalSignalRegexes)
                      || (delta?.MatchesProfessional(text) ?? false);
        var matchedIrrelevant = FirstHardIrrelevantMatch(scopeText);

        // Hard-irrelevant first (more specific reason), but only fatal when no
        // building signal overrides it. Then the allowlist catch-all.
        if (matchedIrrelevant is not null && !hasBuilding)
        {
            return new RelevanceDecision(false, matchedIrrelevant);
        }

        if (!hasKeep)
        {
            return new RelevanceDecision(false, "no building/structural/design signal");
        }

        return new RelevanceDecision(true, null);
    }

    private static bool MatchesAny(string value, Regex[] patterns)
    {
        foreach (var pattern in patterns)
        {
            if (pattern.IsMatch(value))
            {
                return true;
            }
        }

        return false;
    }

    private static string? FirstHardIrrelevantMatch(string value)
    {
        for (var i = 0; i < HardIrrelevantSignals.Length; i++)
        {
            if (HardIrrelevantRegexes[i].IsMatch(value))
            {
                return HardIrrelevantSignals[i];
            }
        }

        return null;
    }

    private static string? FirstAlwaysIrrelevantMatch(string value)
    {
        for (var i = 0; i < AlwaysIrrelevantSignals.Length; i++)
        {
            if (AlwaysIrrelevantRegexes[i].IsMatch(value))
            {
                return AlwaysIrrelevantSignals[i];
            }
        }

        return null;
    }
}

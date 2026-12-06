using System.Net;
using System.Text.RegularExpressions;
using Kor.Opportunities.Core.Ingestion.EmailAdapters;

namespace Kor.Opportunities.Core.Ingestion;

public static partial class StructuralRelevanceGate
{
    public const string BcGovNewsSource = "BCGovNewsRss";
    public const string BdAlertsSource = "BdAlertsMailbox";

    // News needs a building AND a capital-project announcement. The ordinary
    // gate intentionally accepts broader tender/planning vocabulary (including
    // bridges); changing that vocabulary globally would affect other sources.
    private const string NewsBuilding = @"\b(?:buildings?|schools?|classrooms?|elementary|secondary|hospitals?|" +
        @"(?:long[- ]term |complex[- ]|residential )?care (?:homes?|centres?|centers?|facilities|facility)|" +
        @"(?:health|medical|treatment|renal) (?:centres?|centers?|facilities|facility)|" +
        @"housing|homes?|shelters?|apartments?|residences?|dormitor(?:y|ies)|" +
        @"(?:community|recreation|cultural|aquatic|child[- ]?care) (?:centres?|centers?)|" +
        @"museums?|librar(?:y|ies)|theatres?|theaters?|arenas?|gymnasiums?|courthouses?|" +
        @"fire halls?|fire stations?|police stations?|campus|campuses|municipal halls?)\b";
    private const string CapitalAction = @"\b(?:construct(?:ion|ing|ed|s)?|build(?:ing|s)?|built|" +
        @"renovat(?:e|ed|ing|ion|ions)|redevelop(?:ment|ing)?|replac(?:e|ed|ement|ing)|" +
        @"expand(?:ed|ing)?|expansion|upgrad(?:e|es|ed|ing)|retrofit(?:s|ting)?|" +
        @"revitaliz(?:e|ed|ing|ation)|planning|plans?|additions?|capital projects?)\b";
    private static readonly Regex NewsCapitalProject = NewsRegex(
        $@"(?:\b(?:new|first|expanded|replacement)\b[^.!?;\r\n]{{0,100}}{NewsBuilding}|" +
        $@"{CapitalAction}[^.!?;\r\n]{{0,100}}{NewsBuilding}|{NewsBuilding}[^.!?;\r\n]{{0,100}}{CapitalAction})");
    private static readonly Regex NewsPhysicalWork = NewsRegex(
        @"\b(?:construction|constructing|built|renovated|renovation|redevelop(?:ment)?|retrofit|seismic|building permits?)\b");
    private static readonly Regex NewsBuildingAsset = NewsRegex(NewsBuilding);
    private static readonly Regex NewsStatement = NewsRegex(@"\b(?:statements?|sworn in|appointments?|appoints?|appointed|parental leave)\b");
    private static readonly Regex NewsTransport = NewsRegex(
        @"\b(?:bridges?|overpass|highways?|skytrain|tunnel|roadwork|road[- ](?:work|crossing|closure)|" +
        @"lane (?:closures?|reductions?)|traffic[- ](?:pattern|flow)|inspection station|water ?main|sewer|pipeline|culvert)\b");
    private static readonly Regex NewsAdviceOrPolicy = NewsRegex(
        @"\b(?:polic(?:y|ies)|guidelines?|vaccinations?|immunization|health advice|access zones?|" +
        @"PST|SOGI|licensing bylaws|winter weather|CT scanners?|3D[- ]printed splints|rare genetic diseases|cancelled|canceled)\b");
    private static readonly Regex NewsProgram = NewsRegex(
        @"\b(?:program(?:me)?s?|training seats|certification|funding applications|new funding|partnership|" +
        @"co-ordinate emergency responses)\b");
    private static readonly Regex NewsFundingProgram = NewsRegex(@"\bfunding\s+program(?:me)?s?\b");
    private static readonly Regex NewsOperatingPurpose = NewsRegex(
        @"\b(?:new (?:nurses?|doctors?|staff|jobs)|recruitment|staffing|school year|new term)\b");
    private static readonly Regex NewsServices = NewsRegex(@"\b(?:services?|treatments?|therap(?:y|ies))\b");
    private static readonly Regex NewsHtml = NewsRegex(@"<[^>]*>");
    private static readonly Regex NewsWhitespace = NewsRegex(@"\s+");

    /// <summary>Single intake/cleanup entry point. Source-specific rules can
    /// refuse a row, but can never override the ordinary structural gate.</summary>
    public static RelevanceDecision EvaluateForSource(string? sourceName, string? title, string? description, string? buyer)
    {
        if (string.Equals(sourceName, BdAlertsSource, StringComparison.OrdinalIgnoreCase)
            && GenericEmailFormatAdapter.PortalNoticeReason(title) is { } portalReason)
            return new(false, portalReason);

        if (string.Equals(sourceName, BcGovNewsSource, StringComparison.OrdinalIgnoreCase))
        {
            var headline = NewsText(title);
            var summary = NewsText(description);
            var text = headline + " " + summary;
            if (NewsStatement.IsMatch(headline))
                return new(false, "bcgov-statement: statement or appointment, not a capital-project announcement");
            if (NewsTransport.IsMatch(headline)
                || (!NewsCapitalProject.IsMatch(headline) && NewsTransport.IsMatch(summary)))
                return new(false, "bcgov-transport: road, bridge, transit or utility item");
            if (NewsAdviceOrPolicy.IsMatch(headline))
                return new(false, "bcgov-policy-advice: policy, health advice/equipment or temporary service notice");
            if ((NewsProgram.IsMatch(text) && !NewsPhysicalWork.IsMatch(text))
                || NewsFundingProgram.IsMatch(headline) || NewsOperatingPurpose.IsMatch(headline)
                || (NewsFundingProgram.IsMatch(text) && !NewsCapitalProject.IsMatch(headline))
                || (NewsServices.IsMatch(headline) && !NewsPhysicalWork.IsMatch(text)))
                return new(false, "bcgov-program: programme, training or funding without physical building work");
            if (!NewsCapitalProject.IsMatch(headline) && !NewsCapitalProject.IsMatch(summary)
                && !(NewsBuildingAsset.IsMatch(headline) && NewsPhysicalWork.IsMatch(summary)))
                return new(false, "bcgov-no-building-project: no building capital-project announcement in title/summary");

            // Decode RSS markup before applying the same structural vocabulary.
            var structural = Evaluate(headline, summary, buyer);
            return structural.Keep ? structural : new(false, "bcgov-structural: " + structural.RejectReason);
        }

        return Evaluate(title, description, buyer);
    }

    private static string NewsText(string? value) => NewsWhitespace.Replace(
        NewsHtml.Replace(WebUtility.HtmlDecode(value ?? ""), " "), " ")
        .Replace('\u2011', '-').Replace('\u2010', '-').Replace('\u2013', '-').Trim();

    private static Regex NewsRegex(string pattern) => new(pattern,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
}

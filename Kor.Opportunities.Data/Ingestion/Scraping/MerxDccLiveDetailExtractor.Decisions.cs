using System.Globalization;
using AngleSharp.Html.Parser;
using Kor.Opportunities.Core.Ingestion;

namespace Kor.Opportunities.Data.Ingestion.Scraping;

public sealed partial class MerxDccLiveDetailExtractor
{
    private const System.Text.RegularExpressions.RegexOptions IgnoreCase =
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant;

    private static bool Has(string text, string pattern) =>
        System.Text.RegularExpressions.Regex.IsMatch(text, pattern, IgnoreCase);

    public static bool IsApn(string text) => Has(text, @"\bAPN(?:\b|_)|\badvance[ds]? procurement notice\b");

    /// <summary>Reads the actual MERX field containers, retaining the entire description.
    /// Location fields exclude the issuing office and contact address.</summary>
    public static LiveDetailResult ParseHtml(string html)
    {
        var doc = new HtmlParser().ParseDocument(html);
        // Fallbacks must only see page text: embedded scripts/styles can contain
        // example contacts or descriptions even on a login/error page.
        foreach (var tag in doc.QuerySelectorAll(".amendmentTag, script, style, template, noscript")) tag.Remove();
        string Field(string label) => doc.QuerySelectorAll(".mets-field")
            .Where(e => e.QuerySelector(".mets-field-label")?.TextContent.Trim() == label)
            .Select(e => PostingText.ToPlain(e.QuerySelector(".mets-field-body")?.InnerHtml)).FirstOrDefault() ?? "";
        var description = PostingText.ToPlain(doc.QuerySelector("#descriptionText")?.InnerHtml);
        var title = Field("Title");
        var regions = string.Join("; ", doc.QuerySelectorAll(".mets-field")
            .Where(e => Has(e.QuerySelector(".mets-field-label")?.TextContent.Trim() ?? "", @"^Location(?:\s+\d+)?$"))
            .Select(e => e.QuerySelector(".mets-field-body")?.TextContent));
        var contacts = doc.QuerySelectorAll(".no-label .mets-field-body")
            .Select(e => PostingText.ToPlain(e.InnerHtml)).Where(s => s.Length > 0).ToArray();
        var result = ParseDetail(PostingText.ToPlain(doc.Body?.InnerHtml));
        if (description.Length == 0) return result;
        var text = title + "\n" + description;
        var isApn = IsApn(Field("Project Type") + " " + title);
        var closingText = Field("Closing Date");
        // MERX's regional labels: ABT (Alberta) and PCT (Pacific) occur in
        // 20 and 19 of the 151 saved postings. Preserve the published wall clock.
        closingText = System.Text.RegularExpressions.Regex.Replace(closingText, @"\b(?:ABT|PCT)\b",
            match => match.Value == "ABT" ? "MT" : "PT");
        var closing = PublishedClock.ParseDeadline(closingText, "America/Toronto");
        var (value, valueText) = ParseEstimate(description);
        var (model, route) = ParseDelivery(title, description);
        return result with
        {
            Description = description,
            EstimatedValue = value,
            EstimatedValueText = valueText,
            ProjectProvince = ParseProvince(regions, Field("Job Location") + " " + title),
            ContactName = contacts.FirstOrDefault(s => !s.Contains('@') && !s.Any(char.IsDigit)) ?? result.ContactName,
            ContactEmail = contacts.FirstOrDefault(s => s.Contains('@')) ?? result.ContactEmail,
            ContactPhone = contacts.FirstOrDefault(s => Has(s, @"\d{3}[-. ]?\d{4}") && !s.Contains('@')) ?? result.ContactPhone,
            DeliveryModel = model,
            ConsultantRoute = route,
            SecurityLevel = ParseSecurity(text),
            IsAdvanceNotice = isApn,
            NoticeExpiryUtc = isApn ? closing : null,
            SubmissionDeadlineUtc = isApn ? null : closing,
            AnticipatedPostingText = isApn ? ParseAnticipatedPosting(description) : null,
        };
    }

    public static string? ParseAnticipatedPosting(string text)
    {
        const string period = @"(?:(?:Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:tember)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?|Winter|Spring|Summer|Fall|Autumn)\s+20\d{2}|Q[1-4]\s+(?:FY\s*)?(?:20)?\d{2}(?:/\d{2,4})?)";
        var matches = System.Text.RegularExpressions.Regex.Matches(text,
            @"(?:Anticipated\s+Posting\s*(?<step>Step\s+\d+)?\s*:?\s*|(?:initiated|posted|advertised|issued)\s+(?:in\s+)?)(?<period>" + period + ")", IgnoreCase);
        var values = matches.Select(m => (m.Groups["step"].Success ? m.Groups["step"].Value + ": " : "") + m.Groups["period"].Value.Trim()).Distinct().ToArray();
        return values.Length > 0 ? string.Join("; ", values) : null;
    }

    public static (decimal? Value, string? Text) ParseEstimate(string text)
    {
        // Regional source lists publish separate budgets, not one contract value.
        if (Has(text, @"cost estimates[^\n.]*each geographical zone"))
        {
            var zones = System.Text.RegularExpressions.Regex.Matches(text,
                @"(?<zone>Zone\s+\d+\s*[–—-]\s*[^:\r\n]+):[^\r\n$]*\((?<money>\$\s*\d[\d,]*(?:\.\d+)?\s*(?:million|billion|thousand|[MKB])?)\)", IgnoreCase);
            if (zones.Count > 1)
                return (null, string.Join("; ", zones.Select(z => z.Groups["zone"].Value.Trim() + ": " + z.Groups["money"].Value.Trim())));
        }
        // Require an estimate/cost/value context. Security fees, deposits and
        // bonding percentages are not project estimates. Do not assume USD is CAD.
        var m = System.Text.RegularExpressions.Regex.Match(text,
            @"(?:approximate\s+estimate|estimate\s+for\s+this\s+contract|estimated[^\n$.]{0,100}(?:cost|value)|(?:construction|project|contract)\s+(?:cost|value))[^$\n]{0,100}(?<money>\$\s*(?<low>\d[\d,]*(?:\.\d+)?)\s*(?<unit>million|billion|thousand|[MKB])?(?:\s*(?:-|–|—|to)\s*\$?\s*\d[\d,]*(?:\.\d+)?\s*(?<highunit>million|billion|thousand|[MKB])?)?(?:\s*(?:per\s+year|/\s*(?:yr|year)))?)", IgnoreCase);
        if (!m.Success || Has(m.Value + text.Substring(m.Index + m.Length, Math.Min(10, text.Length - m.Index - m.Length)), @"\bUSD\b|US\s*\$")) return (null, null);
        var unit = m.Groups["unit"].Value;
        if (unit.Length == 0) unit = m.Groups["highunit"].Value;
        var multiplier = unit.ToUpperInvariant() switch
        { "M" or "MILLION" => 1_000_000m, "B" or "BILLION" => 1_000_000_000m, "K" or "THOUSAND" => 1_000m, _ => 1m };
        if (!decimal.TryParse(m.Groups["low"].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
            || number <= 0 || number > 999_999_999_999_999.99m / multiplier) return (null, null);
        return (number * multiplier, m.Groups["money"].Value.Trim());
    }

    private static readonly (string Code, string Names, string Bases)[] Provinces =
    {
        ("AB", "Alberta", "Edmonton|Cold Lake|Wainwright|Suffield"),
        ("ON", "Ontario", "Borden|Trenton|Kingston|Petawawa|Ottawa|Uplands|North Bay"),
        ("NB", "New Brunswick", "Gagetown|Petersville"),
        ("NT", "Northwest Territories|NWT", "Yellowknife"),
        ("YT", "Yukon", "Whitehorse"),
        ("BC", "British Columbia", "Esquimalt|Comox|Chilliwack"),
        ("QC", "Quebec|Québec", "Valcartier|Bagotville|St[.-]Jean|Saint[ -]Jean|Montreal|Montréal"),
        ("SK", "Saskatchewan", "Moose Jaw|Dundurn"),
        ("MB", "Manitoba", "Winnipeg|Shilo"),
        ("NL", "Newfoundland(?: and Labrador)?|Labrador", "Goose Bay|Gander"),
        ("NS", "Nova Scotia", "Halifax|Greenwood"),
        ("PE", "Prince Edward Island|PEI", ""),
        ("NU", "Nunavut", "Iqaluit"),
    };

    public static string? ParseProvince(string regions, string projectText)
    {
        var codes = Provinces.Where(p => Has(regions, @"\b(?:" + p.Code + "|" + p.Names + @")\b"))
            .Select(p => p.Code).ToArray();
        if (codes.Length == 0)
            codes = Provinces.Where(p => p.Bases.Length > 0 && Has(projectText, @"\b(?:" + p.Bases + @")\b"))
                .Select(p => p.Code).ToArray();
        return codes.Length > 0 ? string.Join("/", codes)
            : Has(regions, @"all of canada|canada.wide|national") ? "National" : null;
    }

    public static (string? Model, string? Route) ParseDelivery(string title, string description)
    {
        var text = title + "\n" + description;
        var sourceList = Has(title + " " + description[..Math.Min(250, description.Length)], @"source list|\bQRT\b");
        var consultant = Has(title, @"consultant|consulting|architectural|architecture|engineering|geotechnical|A\s*&\s*E|point.cloud|survey");
        if (sourceList) return ("Source list", consultant ? "ConsultantDirect" : "NotApplicable");
        if (Has(title, @"maintenance|ITM\b") && !Has(title, @"hangar|design|construction"))
            return ("Maintenance services", "NotApplicable");
        if (Has(text, @"\bMDB\b|(?:modified\s+)?design[ -]build")) return ("Design-build (MDB)", "JoinDesignBuildTeam");
        if (Has(text, @"construction management")) return ("Construction management", "ViaContractor");
        if (Has(title, @"standing offer|\bSOA\b"))
            return ("Standing offer", consultant ? "ConsultantDirect" : "ViaContractor");
        if (consultant) return ("Consultant services", "ConsultantDirect");
        if (Has(text, @"construction"))
            return (Has(text, @"\bRFEOI\b|request for expressions? of interest|two.step|2.step")
                ? "Construction / RFEOI" : "Construction", "ViaContractor");
        return (null, null);
    }

    public static string? ParseSecurity(string text)
    {
        // Base Program sponsorship options describe possible levels across projects.
        if (Has(text, @"security clearance level for each contract is listed in the attached list of projects"))
            return "Per project list";
        var contract = System.Text.RegularExpressions.Regex.Match(text,
            @"(?:anticipated security clearance level for this contract is|anticipated industrial security requirements of this project will be at)\s+(?<level>[^.\r\n]+)", IgnoreCase);
        if (contract.Success) text = contract.Groups["level"].Value;
        if (contract.Success && Has(text, @"(?:FSC|facility security clearance)[^\r\n]*\bsecret\b")) return "FSC Secret";
        if (contract.Success && Has(text, @"(?:FSC|facility security clearance)[^\r\n]*\bprotected(?:\s+[AB])?\b")) return "FSC Protected";
        if (Has(text, @"\bDOS\b|designated organi[sz]ation screening")) return "DOS";
        if (Has(text, @"\breliability\b")) return "Reliability";
        if (Has(text, @"no security requirements|without security requirements")) return "None";
        return null;
    }
}

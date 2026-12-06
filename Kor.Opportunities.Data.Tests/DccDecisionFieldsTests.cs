using AngleSharp.Html.Parser;
using Kor.Opportunities.Data.Ingestion.Scraping;
using Xunit;

namespace Kor.Opportunities.Data.Tests;

public sealed class DccDecisionFieldsTests
{
    internal static string Fixture(string prefix)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Dcc");
        using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
        var fixture = manifest.RootElement.EnumerateArray().Select(e => e.GetProperty("fixture").GetString()!)
            .Single(f => f.StartsWith(prefix, StringComparison.Ordinal) && f.EndsWith(".html", StringComparison.Ordinal));
        return File.ReadAllText(Path.Combine(folder, fixture));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullPageFallbackIgnoresScriptAndStyleDescriptionsAndContacts(bool withSavedDescription)
    {
        const string poison = "Description A false project description that must never be stored Dates Contact Information Fake Person 613-555-1234 fake@example.test";
        var saved = withSavedDescription ? Fixture("CN88357") : "<main>Please sign in</main>";
        var result = MerxDccLiveDetailExtractor.ParseHtml("<!doctype html><html><head><style>" + poison +
            "</style></head><body><script>" + poison + "</script>" + saved + "</body></html>");
        if (withSavedDescription)
        {
            var expected = MerxDccLiveDetailExtractor.ParseHtml(saved);
            Assert.Equal(expected.Description, result.Description);
            Assert.Equal(expected.ContactName, result.ContactName);
            Assert.Equal(expected.ContactEmail, result.ContactEmail);
            Assert.Equal(expected.ContactPhone, result.ContactPhone);
        }
        else
        {
            Assert.Null(result.Description);
            Assert.Null(result.ContactName);
            Assert.Null(result.ContactEmail);
            Assert.Null(result.ContactPhone);
        }
    }

    [Theory]
    [InlineData("GA260034", 100000000, "NB", "Design-build (MDB)", "DOS", "JoinDesignBuildTeam", false)]
    [InlineData("CN88357", 19000000, "AB", "Design-build (MDB)", "DOS", "JoinDesignBuildTeam", true)]
    [InlineData("APN_MPYK0033", 40000000, "NT", "Design-build (MDB)", "DOS", "JoinDesignBuildTeam", true)]
    [InlineData("HQ04022", 11000000, "NB", "Design-build (MDB)", "DOS", "JoinDesignBuildTeam", true)]
    [InlineData("APN_WA255006", 17000000, "ON", "Design-build (MDB)", "FSC Secret", "JoinDesignBuildTeam", true)]
    [InlineData("APN_OT261001", 180000000, "ON", "Design-build (MDB)", "FSC Secret", "JoinDesignBuildTeam", true)]
    [InlineData("APN_88280", 168000000, "ON", "Construction / RFEOI", "DOS", "ViaContractor", true)]
    [InlineData("TRS18081", 12500000, "ON", "Construction / RFEOI", "DOS", "ViaContractor", false)]
    [InlineData("HQ0683C1", 38000000, "QC", "Construction", "DOS", "ViaContractor", true)]
    [InlineData("APN__NPYKCM01", 50000000, "YT", "Construction management", "DOS", "ViaContractor", true)]
    [InlineData("BA900544", 105000000, "QC", "Construction management", "DOS", "ViaContractor", true)]
    [InlineData("SNML2629", 500000, "QC", "Standing offer", "DOS", "ConsultantDirect", false)]
    [InlineData("WRO26SO1", 3000000, "AB/SK/MB", "Standing offer", null, "ConsultantDirect", false)]
    public void SavedPostingsCarryDecisionFields(string prefix, long value, string province, string model,
        string? security, string route, bool apn)
    {
        var r = MerxDccLiveDetailExtractor.ParseHtml(Fixture(prefix));
        Assert.Equal((decimal)value, r.EstimatedValue);
        Assert.Equal(province, r.ProjectProvince);
        Assert.Equal(model, r.DeliveryModel);
        Assert.Equal(security, r.SecurityLevel);
        Assert.Equal(route, r.ConsultantRoute);
        Assert.Equal(apn, r.IsAdvanceNotice);
        Assert.NotNull(r.ContactEmail);
        Assert.NotNull(r.ContactName);
        Assert.Contains("@dcc-cdc.gc.ca", r.ContactEmail, StringComparison.OrdinalIgnoreCase);
        if (apn) { Assert.Null(r.SubmissionDeadlineUtc); Assert.NotNull(r.NoticeExpiryUtc); }
        else { Assert.NotNull(r.SubmissionDeadlineUtc); Assert.Null(r.NoticeExpiryUtc); }
    }

    [Theory]
    [InlineData("CN88357", "February 2027")]
    [InlineData("APN_MPYK0033", "Winter 2027")]
    [InlineData("APN_WA255006", "Q4 FY26/27")]
    [InlineData("HQ04022", "Feb 2027")]
    [InlineData("APN_88280", "Step 1: January 2027; Step 2: February 2027")]
    public void AnticipatedPostingRetainsPublisherPrecision(string prefix, string expected)
        => Assert.Equal(expected, MerxDccLiveDetailExtractor.ParseHtml(Fixture(prefix)).AnticipatedPostingText);

    [Fact]
    public void PointCloudConsultantSourceListIsDirectAndDoesNotInventASingleZoneEstimate()
    {
        var r = MerxDccLiveDetailExtractor.ParseHtml(Fixture("APN_ER26BD"));
        Assert.Equal("ConsultantDirect", r.ConsultantRoute);
        Assert.Equal("Source list", r.DeliveryModel);
        Assert.Equal("National", r.ProjectProvince);
        Assert.Null(r.EstimatedValue);
        Assert.Equal("Zone 1 – Central: $7.5M; Zone 2 – Atlantic: $3.75M; Zone 3 – Western/Pacific: $6.25M", r.EstimatedValueText);
        Assert.Equal("Spring 2027", r.AnticipatedPostingText);
    }

    [Fact]
    public void EverySavedFixtureRequiresAContractSpecificStatementForFscSecret()
    {
        // Covers every saved HTML page, including listings. Does not read attachments or
        // prove security levels on unsaved postings; a new publisher wording may be missed.
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Dcc"), "*.html");
        Assert.Equal(158, files.Length);
        var unsupported = files.Where(file =>
        {
            var r = MerxDccLiveDetailExtractor.ParseHtml(File.ReadAllText(file));
            if (r.SecurityLevel != "FSC Secret") return false;
            return !System.Text.RegularExpressions.Regex.IsMatch(r.Description ?? "",
                @"The anticipated (?:security clearance level for this contract is|industrial security requirements of this project will be at) [^.\r\n]*(?:Facility Security Clearance|FSC)[^.\r\n]*\bSecret\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }).Select(Path.GetFileName).ToArray();
        Assert.Empty(unsupported);
    }

    [Fact]
    public void EverySavedBaseProgramBoilerplateDefersToTheProjectList()
    {
        var postings = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Dcc"), "*.html")
            .Select(file => (File: Path.GetFileName(file), Result: MerxDccLiveDetailExtractor.ParseHtml(File.ReadAllText(file))))
            .Where(p => p.Result.Description?.Contains("Reliability/DOS and FSC/Secret", StringComparison.OrdinalIgnoreCase) == true
                && p.Result.Description.Contains("is listed in the attached list of projects", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.Equal(31, postings.Length);
        Assert.Empty(postings.Where(p => p.Result.SecurityLevel != "Per project list").Select(p => p.File));
    }

    [Theory]
    [InlineData("Designated Organization Screening (DOS)", "DOS")]
    [InlineData("Facility Security Clearance (FSC) at the level of Secret", "FSC Secret")]
    public void ContractSecurityTakesPrecedenceOverSponsorshipBoilerplate(string requirement, string expected)
    {
        var description = MerxDccLiveDetailExtractor.ParseHtml(Fixture("CN88357")).Description!
            .Replace("Designated Organization Screening (DOS)", requirement);
        Assert.Equal(expected, MerxDccLiveDetailExtractor.ParseSecurity(
            "Sponsorship is available for Reliability/DOS and FSC/Secret.\n" + description));
    }

    [Fact]
    public void RetainsFullDescriptionRangeAndCorrectClock()
    {
        var edmonton = MerxDccLiveDetailExtractor.ParseHtml(Fixture("CN88357"));
        Assert.True(edmonton.Description!.Length > 7000);
        Assert.DoesNotContain("<br", edmonton.Description);
        Assert.Contains("7. Disclaimer", edmonton.Description);
        Assert.Equal(new DateTimeOffset(2027, 2, 1, 14, 0, 0, TimeSpan.FromHours(-7)), edmonton.NoticeExpiryUtc);
        var hangar = MerxDccLiveDetailExtractor.ParseHtml(Fixture("APN_OT261001"));
        Assert.Equal("$180M-$220M", hangar.EstimatedValueText);
        Assert.Equal(new DateTime(2027, 1, 22), MerxDccLiveDetailExtractor.ParseHtml(Fixture("GA260034")).SubmissionDeadlineUtc!.Value.Date);
    }

    [Fact]
    public void ListingApnsHaveExpiryAndNoBidDeadline_RegionsAreUsed()
    {
        var parser = new HtmlParser();
        var rows = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Dcc"), "listing-*.html")
            .SelectMany(f => parser.ParseDocument(File.ReadAllText(f)).QuerySelectorAll("tr.mets-table-row")).ToArray();
        Assert.Equal(151, rows.Length);
        foreach (var row in rows)
        {
            var title = row.QuerySelector("a.solicitation-link")!.TextContent;
            var apn = MerxDccLiveDetailExtractor.IsApn(title + " " + row.QuerySelector(".sol-num")!.TextContent);
            var date = row.QuerySelector(".sol-closing-date .date-value")!.TextContent.Trim();
            Assert.NotNull(MerxDccScraper.ParseMerxClosingDate(date));
            Assert.Equal(apn, MerxDccScraper.ParseMerxClosingDate(date, apn) is null);
        }
    }

    [Fact]
    public void EverySavedConstructionSourceListIsNotApplicable()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Dcc"), "*.html")
            .Where(f => !Path.GetFileName(f).StartsWith("listing-"));
        var count = 0;
        foreach (var file in files)
        {
            var doc = new HtmlParser().ParseDocument(File.ReadAllText(file));
            foreach (var tag in doc.QuerySelectorAll(".amendmentTag")) tag.Remove();
            var title = doc.QuerySelectorAll(".mets-field").First(e => e.QuerySelector(".mets-field-label")?.TextContent.Trim() == "Title")
                .QuerySelector(".mets-field-body")!.TextContent;
            if (!title.Contains("Construction", StringComparison.OrdinalIgnoreCase)
                || !(title.Contains("Source List", StringComparison.OrdinalIgnoreCase) || title.Contains("QRT", StringComparison.OrdinalIgnoreCase))) continue;
            count++;
            Assert.Equal("NotApplicable", MerxDccLiveDetailExtractor.ParseHtml(File.ReadAllText(file)).ConsultantRoute);
        }
        Assert.True(count >= 37, $"Only {count} construction source lists in saved corpus.");
    }

    public static IEnumerable<object[]> Bases => new Dictionary<string, string>
    {
        ["AB"] = "Edmonton|Cold Lake|Wainwright|Suffield",
        ["ON"] = "Borden|Trenton|Kingston|Petawawa|Ottawa|Uplands|North Bay",
        ["NB"] = "Gagetown", ["NT"] = "Yellowknife", ["YT"] = "Whitehorse",
        ["BC"] = "Esquimalt|Comox|Chilliwack", ["QC"] = "Valcartier|Bagotville|St-Jean|Montreal",
        ["SK"] = "Moose Jaw|Dundurn", ["MB"] = "Winnipeg|Shilo", ["NL"] = "Goose Bay|Gander",
        ["NS"] = "Halifax|Greenwood",
    }.SelectMany(p => p.Value.Split('|').Select(b => new object[] { b, p.Key }));

    [Theory]
    [MemberData(nameof(Bases))]
    public void BaseFallbackWithoutMerxRegionUsesTestedTable(string baseName, string province)
    {
        // Fault injection into the saved Edmonton page: no structured region,
        // a different project base, and an unrelated national issuing office.
        var doc = new HtmlParser().ParseDocument(Fixture("CN88357"));
        foreach (var e in doc.QuerySelectorAll(".mets-field"))
        {
            var label = e.QuerySelector(".mets-field-label")?.TextContent.Trim();
            if (label == "Location") e.QuerySelector(".mets-field-body")!.TextContent = "Canada";
            if (label is "Title" or "Job Location") e.QuerySelector(".mets-field-body")!.TextContent = "Office building at CFB " + baseName;
        }
        Assert.Equal(province, MerxDccLiveDetailExtractor.ParseHtml(doc.DocumentElement.OuterHtml).ProjectProvince);
    }

    [Theory]
    [InlineData("$180M - $220M", 180000000)]
    [InlineData("$12.5M", 12500000)]
    [InlineData("$500,000", 500000)]
    public void EstimateVariantsKeepPublishedRange(string money, long value)
    {
        var r = MerxDccLiveDetailExtractor.ParseHtml(Fixture("CN88357").Replace("$19M", money));
        Assert.Equal((decimal)value, r.EstimatedValue);
        Assert.Equal(money, r.EstimatedValueText);
    }

    [Fact]
    public void UnknownAndForeignAmountsAreNotGuessed_QuarterRetainsFiscalYear()
    {
        var description = MerxDccLiveDetailExtractor.ParseHtml(Fixture("CN88357")).Description!;
        Assert.Null(MerxDccLiveDetailExtractor.ParseEstimate(description.Replace("$19M", "TBD").Replace("$19,000,000", "TBD")).Value);
        Assert.Null(MerxDccLiveDetailExtractor.ParseEstimate(description.Replace("$19M", "$19M USD")).Value);
        Assert.Equal("Q4 2026/27", MerxDccLiveDetailExtractor.ParseHtml(Fixture("APN_WA255006")
            .Replace("Q4 FY26/27", "Q4 2026/27")).AnticipatedPostingText);
    }

    [Theory]
    [InlineData("Facility Security Clearance (FSC) at the level of Protected B", "FSC Protected")]
    [InlineData("Reliability status", "Reliability")]
    [InlineData("no security requirements", "None")]
    public void ExplicitSecurityRequirementsHaveDeterministicValues(string requirement, string expected)
    {
        var description = MerxDccLiveDetailExtractor.ParseHtml(Fixture("CN88357")).Description!;
        Assert.Equal(expected, MerxDccLiveDetailExtractor.ParseSecurity(description.Replace("Designated Organization Screening (DOS)", requirement)));
    }

    [Fact]
    public void MaintenancePostingIsNotConsultantWork()
        => Assert.Equal("NotApplicable", MerxDccLiveDetailExtractor.ParseHtml(Fixture("APN_87829")).ConsultantRoute);
}

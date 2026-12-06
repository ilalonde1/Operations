using System.Security.Cryptography;
using System.Text.Json;
using Kor.Opportunities.Data.Ingestion.Scraping;
using Xunit;

namespace Kor.Opportunities.Data.Tests;

// Offline artifact checks: current hashes, complete inventory and the retained
// repeated-description edge case. Original HTTP pages are absent, so their recorded
// hashes cannot be independently verified; incorrect original provenance escapes this check.
public sealed class DccFixtureProvenanceTests
{
    [Fact]
    public void ManifestCoversEveryTrimmedHtmlFileAndPreservesExplicitProvenanceLimits()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Dcc");
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
        var inventory = manifest.RootElement.EnumerateArray().ToArray();
        Assert.Equal(159, inventory.Length);
        var entries = inventory.Where(e => e.GetProperty("fixture").GetString()!.EndsWith(".html", StringComparison.Ordinal)).ToArray();
        Assert.Equal(158, entries.Length);
        Assert.Equal(Directory.GetFiles(folder, "*.html").Select(Path.GetFileName).Order(),
            entries.Select(e => e.GetProperty("fixture").GetString()).Order());
        foreach (var entry in entries)
        {
            var name = entry.GetProperty("fixture").GetString()!;
            Assert.Equal("2026-12-05", entry.GetProperty("retrievedDate").GetString());
            Assert.StartsWith("https://www.merx.com/", entry.GetProperty("url").GetString());
            var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, name)))).ToLowerInvariant();
            Assert.Equal(hash, entry.GetProperty("fixtureSha256").GetString());
            if (name.StartsWith("listing-", StringComparison.Ordinal))
            {
                Assert.Equal(JsonValueKind.Null, entry.GetProperty("downloadSha256").ValueKind);
                Assert.Matches("^[0-9a-f]{64}$", entry.GetProperty("preTrimSha256").GetString());
                Assert.Contains("not recorded", entry.GetProperty("provenanceNote").GetString());
            }
            else Assert.Matches("^[0-9a-f]{64}$", entry.GetProperty("downloadSha256").GetString());
        }
        Assert.Contains(entries, e => e.GetProperty("fixture").GetString() == "SL24SL01_CN83687.html");
        Assert.Contains(entries, e => e.GetProperty("fixture").GetString() == "TRS18081_73944-Step-1.html");
        var pdf = Assert.Single(inventory, e => e.GetProperty("fixture").GetString()!.EndsWith(".pdf", StringComparison.Ordinal));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, pdf.GetProperty("fixture").GetString()!))))
            .ToLowerInvariant(), pdf.GetProperty("fixtureSha256").GetString());
        Assert.Equal(JsonValueKind.Null, pdf.GetProperty("downloadSha256").ValueKind);
        Assert.Contains("does not independently prove", pdf.GetProperty("provenanceNote").GetString());
    }

    [Fact]
    public void WinnipegRetainsRepeatedSourceDescription()
    {
        var description = MerxDccLiveDetailExtractor.ParseHtml(DccDecisionFieldsTests.Fixture("APN26_27 Base Program Winnipeg")).Description!;
        Assert.Equal(2, description.Split('\n').Count(line => line == "ADVANCE PROCUREMENT NOTICE"));
        Assert.Equal(2, description.Split('\n').Count(line => line == "PURPOSE OF THIS ADVANCE PROCUREMENT NOTICE"));
    }

    [Theory]
    [InlineData("APN_NP26TSS_88283", true)]
    [InlineData("AR26SLME_88213", false)]
    [InlineData("KN27SL01", true)]
    public void MissingProjectTypeIsPreservedAndTitleDeterminesApn(string fixture, bool apn)
    {
        var html = DccDecisionFieldsTests.Fixture(fixture);
        Assert.DoesNotContain(">Project Type<", html);
        Assert.Equal(apn, MerxDccLiveDetailExtractor.ParseHtml(html).IsAdvanceNotice);
    }

    [Theory]
    [InlineData("PROG2627BA")]
    [InlineData("PROG2627SN")]
    public void NppProjectTypeDoesNotOverrideExplicitApnTitle(string fixture)
    {
        var html = DccDecisionFieldsTests.Fixture(fixture);
        Assert.Contains("NPP", html);
        var result = MerxDccLiveDetailExtractor.ParseHtml(html);
        Assert.True(result.IsAdvanceNotice);
        Assert.NotNull(result.NoticeExpiryUtc);
        Assert.Null(result.SubmissionDeadlineUtc);
    }

    [Fact]
    public void EverySavedClosingDateSurvivesDetailParsing()
    {
        // All 151 structured closing fields, including MERX ABT and PCT labels.
        // Does not certify clocks or date formats absent from this saved corpus.
        var folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Dcc");
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
        var postings = manifest.RootElement.EnumerateArray().Where(e => e.TryGetProperty("number", out _)).ToArray();
        Assert.Equal(151, postings.Length);
        var missing = postings.Select(e => e.GetProperty("fixture").GetString()!).Where(file =>
        {
            var result = MerxDccLiveDetailExtractor.ParseHtml(File.ReadAllText(Path.Combine(folder, file)));
            return (result.IsAdvanceNotice ? result.NoticeExpiryUtc : result.SubmissionDeadlineUtc) is null;
        }).ToArray();
        Assert.True(missing.Length == 0, "Unparsed closing fields: " + string.Join(", ", missing));
    }

    [Fact]
    public void CapturedInconsistenciesRemainExplicitInsteadOfBeingCorrectedByInference()
    {
        var shilo = MerxDccLiveDetailExtractor.ParseHtml(DccDecisionFieldsTests.Fixture("APN26_27 Base Program Shilo"));
        Assert.Equal("MB", shilo.ProjectProvince);
        Assert.Equal(new DateTimeOffset(2027, 3, 31, 14, 0, 0, TimeSpan.FromHours(-6)), shilo.NoticeExpiryUtc);
        var contact = MerxDccLiveDetailExtractor.ParseHtml(DccDecisionFieldsTests.Fixture("APN_OR26SLPA"));
        Assert.Equal("Stephen Recoskie", contact.ContactName);
        Assert.Equal("PCO@dcc-cdc.gc.ca", contact.ContactEmail);
        Assert.Contains("Sarah.lemay@dcc-cdc.gc.ca", contact.Description);
        var regions = MerxDccLiveDetailExtractor.ParseHtml(DccDecisionFieldsTests.Fixture("APN_RPOP033__84735"));
        Assert.Equal(new[] { "MB", "NT", "NU", "YT" }, regions.ProjectProvince!.Split('/').Order());
        var valcartier = MerxDccLiveDetailExtractor.ParseHtml(DccDecisionFieldsTests.Fixture("PROG2627VR"));
        Assert.Equal("QC", valcartier.ProjectProvince);
        Assert.Contains("MONTREAL GARRISON", valcartier.Description);
        Assert.Contains("VALCARTIER GARRISON", DccDecisionFieldsTests.Fixture("PROG2627VR"));
        var sourceList = MerxDccLiveDetailExtractor.ParseHtml(DccDecisionFieldsTests.Fixture("CH250003_CN84604"));
        Assert.Contains("July 17, 2025", sourceList.Description);
        Assert.False(sourceList.IsAdvanceNotice);
        Assert.Equal(new DateTimeOffset(2028, 7, 17, 14, 0, 0, TimeSpan.FromHours(-7)), sourceList.SubmissionDeadlineUtc);
        Assert.Null(sourceList.NoticeExpiryUtc);
        Assert.Contains("\n.\n", MerxDccLiveDetailExtractor.ParseHtml(DccDecisionFieldsTests.Fixture("CH250006_CN84607")).Description);
        Assert.Contains("TT200002_85462", MerxDccLiveDetailExtractor.ParseHtml(DccDecisionFieldsTests.Fixture("TT200006_85462")).Description);
    }
}

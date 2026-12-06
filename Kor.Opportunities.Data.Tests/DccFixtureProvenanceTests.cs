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
        var entries = manifest.RootElement.EnumerateArray().ToArray();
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
    }

    [Fact]
    public void WinnipegRetainsRepeatedSourceDescription()
    {
        var description = MerxDccLiveDetailExtractor.ParseHtml(DccDecisionFieldsTests.Fixture("APN26_27 Base Program Winnipeg")).Description!;
        Assert.Equal(2, description.Split('\n').Count(line => line == "ADVANCE PROCUREMENT NOTICE"));
        Assert.Equal(2, description.Split('\n').Count(line => line == "PURPOSE OF THIS ADVANCE PROCUREMENT NOTICE"));
    }
}

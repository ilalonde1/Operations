using Kor.Opportunities.Data.Ingestion.Scraping;
using Xunit;

namespace Kor.Opportunities.Data.Tests;

public sealed class DccAwardsScraperTests
{
    [Fact]
    public async Task SingletonScraperGetsAndDisposesAClientForEachFetch()
    {
        var factory = new RecordingFactory();
        var scraper = new DccAwardsScraper(factory);
        var source = new Kor.Opportunities.Core.Models.OpportunitySource { BaseUrl = "https://dcc.test/report.pdf" };
        // Deliberate HTTP failure avoids dependence on today's date and exercises disposal on errors.
        for (var i = 0; i < 2; i++)
            await Assert.ThrowsAsync<HttpRequestException>(() => scraper.FetchAsync(source, new Dictionary<string, string>(), CancellationToken.None));
        Assert.Equal(2, factory.Handlers.Count);
        Assert.All(factory.Handlers, handler => Assert.True(handler.Disposed));
    }

    private sealed class RecordingFactory : IHttpClientFactory
    {
        internal List<FailedDownload> Handlers { get; } = [];
        public HttpClient CreateClient(string name)
        {
            Assert.Equal(DccAwardsScraper.ClientName, name);
            var handler = new FailedDownload();
            Handlers.Add(handler);
            return new HttpClient(handler);
        }
    }

    private sealed class FailedDownload : HttpMessageHandler
    {
        internal bool Disposed { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }

    private static byte[] Pdf() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
        "Fixtures", "Dcc", "Recently_Awarded_Contracts-20261205.pdf"));

    [Fact]
    public void SavedPdfRecoversAll117ContractsIncludingScrambledFirstPage()
    {
        var awards = DccAwardsScraper.ParsePdf(Pdf(), "https://dcc.example/report.pdf");
        Assert.Equal(117, awards.Count);
        Assert.Equal(117, awards.Select(a => a.ExternalReference).Distinct().Count());
        Assert.All(awards, a => Assert.Equal(a.ContractNumber, a.ExternalReference));
        var first = Assert.Single(awards, a => a.ContractNumber == "88499");
        Assert.Equal("Standard Operating Procedures (SOP)", first.Title);
        Assert.Equal("AECOM Canada ULC (Ottawa)", first.AwardedToOrganization);
        Assert.Equal(31528.35m, first.ContractValue);
        Assert.Equal("BFC, Bagotville (QC)", first.IssuingLocation);
        var wrapped = Assert.Single(awards, a => a.ContractNumber == "88059");
        Assert.Equal("Architecture49 Inc. (Vancouver)", wrapped.AwardedToOrganization);
        Assert.Contains("Con Vault Fueling Systems", wrapped.Title);
        Assert.Null(Assert.Single(awards, a => a.ContractNumber == "87706").ContractValue);
        Assert.Empty(Assert.Single(awards, a => a.ContractNumber == "87514").AwardedToOrganization);
        Assert.EndsWith("Oromocto, NB", Assert.Single(awards, a => a.ContractNumber == "88011").IssuingLocation);
        Assert.EndsWith("NL", Assert.Single(awards, a => a.ContractNumber == "87718").IssuingLocation);
        Assert.EndsWith("Ontario", Assert.Single(awards, a => a.ContractNumber == "87804").IssuingLocation);
        Assert.Equal(new DateTime(2026, 11, 5), awards.Min(a => a.AwardedAtUtc)!.Value.Date);
        Assert.Equal(new DateTime(2026, 12, 4), awards.Max(a => a.AwardedAtUtc)!.Value.Date);
        Assert.Equal(awards, DccAwardsScraper.ParsePdf(Pdf(), "https://dcc.example/report.pdf"));
    }

    [Fact]
    public void FrozenReportFailsFreshnessCheck()
    {
        var awards = DccAwardsScraper.ParsePdf(Pdf(), "fixture");
        DccAwardsScraper.EnsureFresh(awards, new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero));
        Assert.Throws<InvalidDataException>(() => DccAwardsScraper.EnsureFresh(awards, new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.Throws<InvalidDataException>(() => DccAwardsScraper.EnsureFresh([], DateTimeOffset.UtcNow));
    }
}

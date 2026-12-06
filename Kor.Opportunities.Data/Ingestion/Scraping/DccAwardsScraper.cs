using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Opportunities.Core.Ingestion;
using Kor.Opportunities.Core.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Kor.Opportunities.Data.Ingestion.Scraping;

/// <summary>DCC's public award PDF. Uses table coordinates, not PDF content-stream
/// order (which interleaves adjacent cells). Persistence/canonical resolution is
/// owned by AwardIngestionService and SqlOpportunityAwardStore.</summary>
public sealed class DccAwardsScraper(IHttpClientFactory httpFactory) : IAwardProvider
{
    public const string ClientName = "DccAwards";
    public OpportunitySourceType SourceType => OpportunitySourceType.DccAwards;

    public async Task<IReadOnlyList<AwardCandidate>> FetchAsync(OpportunitySource source,
        IReadOnlyDictionary<string, string> sourceConfig, CancellationToken ct)
    {
        using var http = httpFactory.CreateClient(ClientName);
        var bytes = await http.GetByteArrayAsync(source.BaseUrl, ct).ConfigureAwait(false);
        var awards = ParsePdf(bytes, source.BaseUrl);
        EnsureFresh(awards, DateTimeOffset.UtcNow);
        return awards;
    }

    internal static void EnsureFresh(IReadOnlyList<AwardCandidate> awards, DateTimeOffset now)
    {
        if (awards.Count == 0 || awards.Max(a => a.AwardedAtUtc) is not { } newest || newest < now.AddDays(-45))
            throw new InvalidDataException("DCC award report is empty or has no awards in the past 45 days.");
    }

    public static IReadOnlyList<AwardCandidate> ParsePdf(byte[] bytes, string sourceUrl)
    {
        using var pdf = PdfDocument.Open(bytes);
        var results = new List<AwardCandidate>();
        var table = new List<(Word Word, double Y)>();
        foreach (var page in pdf.GetPages())
        {
            // Fail visibly on a changed layout instead of associating the wrong firm/value.
            if (Math.Abs(page.Width - 792) > 1 || Math.Abs(page.Height - 612) > 1)
                throw new InvalidDataException("DCC award PDF page layout changed.");
            var words = page.GetWords().ToArray();
            if (!words.Any(w => w.BoundingBox.Left >= 89 && w.BoundingBox.Left < 150 && Regex.IsMatch(w.Text, @"^\d{5}$")))
                throw new InvalidDataException($"No contract rows on DCC award page {page.Number}.");
            // Treat pages as one long table. Three rows in the saved report have
            // their location's final line at the top of the following page.
            table.AddRange(words.Where(w => w.BoundingBox.Bottom > 60 && w.BoundingBox.Bottom < 530)
                .Select(w => (w, w.BoundingBox.Bottom - (page.Number - 1) * 612)));
        }
        var anchors = table.Where(w => w.Word.BoundingBox.Left >= 89 && w.Word.BoundingBox.Left < 150
            && Regex.IsMatch(w.Word.Text, @"^\d{5}$"))
            .OrderByDescending(w => w.Y).ToArray();
        for (var i = 0; i < anchors.Length; i++)
        {
            var top = anchors[i].Y + 1;
            var bottom = i + 1 < anchors.Length ? anchors[i + 1].Y + 1 : double.MinValue;
            var row = table.Where(w => w.Y <= top && w.Y > bottom).ToArray();
            string Cell(double left, double right) => string.Join(" ", row
                .Where(w => w.Word.BoundingBox.Left >= left && w.Word.BoundingBox.Left < right)
                .GroupBy(w => Math.Round(w.Y))
                .OrderByDescending(g => g.Key)
                .SelectMany(g => g.OrderBy(w => w.Word.BoundingBox.Left)).Select(w => w.Word.Text));
            var project = Cell(32, 89);
            var contract = anchors[i].Word.Text;
            var title = Cell(202, 358);
            var location = Cell(358, 415);
            var date = Cell(415, 464);
            var amount = Cell(464, 528);
            var firm = Cell(528, 635);
            var city = Cell(635, 698);
            var province = Cell(698, 749);
            if (string.IsNullOrWhiteSpace(project) || string.IsNullOrWhiteSpace(title)
                || !DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var awarded))
                throw new InvalidDataException($"Incomplete DCC award row {contract}.");
            decimal? value = null;
            if (amount.Length > 0)
            {
                if (!decimal.TryParse(amount.Replace("$", "").Replace(" ", ""), NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var parsed))
                    throw new InvalidDataException($"Invalid DCC award amount for {contract}.");
                value = parsed;
            }
            results.Add(new AwardCandidate
            {
                ExternalReference = contract, ContractNumber = contract,
                Title = title, AwardingOrganization = "Defence Construction Canada",
                AwardedToOrganization = firm, ContractValue = value, ContractCurrency = "CAD",
                AwardedAtUtc = new DateTimeOffset(awarded, TimeSpan.Zero), IssuingLocation = location,
                SupplierAddress = string.Join(", ", new[] { city, province }.Where(s => s.Length > 0)),
                SourceUrl = sourceUrl,
                RawJson = JsonSerializer.Serialize(new { project, contract, merx = Cell(151, 202), title, location, date, amount, firm, city, province }),
            });
        }
        if (results.Select(a => a.ExternalReference).Distinct(StringComparer.Ordinal).Count() != results.Count)
            throw new InvalidDataException("DCC award PDF contains duplicate contract numbers.");
        return results;
    }
}

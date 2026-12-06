using System.Data;
using Kor.Opportunities.Core.Models;
using Kor.Opportunities.Data.Ingestion.Scraping;
using Kor.Opportunities.Data.Opportunities;
using Xunit;

namespace Kor.Opportunities.Data.Tests;

// Offline tests: DataTable reader ordinals only.
// No SQL executes. These do not prove schema compatibility, INSERT/UPDATE execution,
// affected row counts, stored values, triggers, or concurrency. A trigger overwriting
// NoticeExpiryUtc would escape this suite; no local database is used or required.
public sealed class DccDecisionPersistenceTests
{
    private static Opportunity FromFixture(string prefix)
    {
        var r = MerxDccLiveDetailExtractor.ParseHtml(DccDecisionFieldsTests.Fixture(prefix));
        return new Opportunity
        {
            Id = 1, OpportunityKey = "MERXDCC-" + prefix, Name = prefix, BuyerName = "Defence Construction Canada",
            PostingDescription = r.Description, EstimatedValue = r.EstimatedValue, EstimatedValueText = r.EstimatedValueText,
            ProjectProvince = r.ProjectProvince, DeliveryModel = r.DeliveryModel, SecurityLevel = r.SecurityLevel,
            ConsultantRoute = r.ConsultantRoute, IsAdvanceNotice = r.IsAdvanceNotice,
            NoticeExpiryUtc = r.NoticeExpiryUtc, AnticipatedPostingText = r.AnticipatedPostingText,
            SubmissionDeadlineUtc = r.SubmissionDeadlineUtc, BuyerContactName = r.ContactName,
            BuyerContactEmail = r.ContactEmail, BuyerContactPhone = r.ContactPhone,
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StoreReadsFixtureFieldsFromBothOutputAndScoringSelect(bool withScoring)
    {
        var expected = FromFixture("CN88357");
        using var table = new DataTable();
        var values = new List<object>();
        foreach (var column in SqlOpportunityStore.PersistedColumns.Split(',').Select(s => s.Trim()))
        {
            var property = typeof(Opportunity).GetProperty(column)!;
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            var value = property.GetValue(expected);
            if (type.IsEnum) { type = typeof(int); if (value is not null) value = Convert.ToInt32(value); }
            if (type == typeof(DateOnly)) { type = typeof(DateTime); if (value is DateOnly date) value = date.ToDateTime(TimeOnly.MinValue); }
            table.Columns.Add(column, type);
            values.Add(value ?? DBNull.Value);
        }
        if (withScoring)
        {
            table.Columns.Add("ScoringDescription", typeof(string)); values.Add("observation description");
            table.Columns.Add("ScoringSources", typeof(string)); values.Add("[{\"SourceType\":19}]");
        }
        table.Rows.Add(values.ToArray());
        using var reader = table.CreateDataReader();
        Assert.True(reader.Read());
        var actual = SqlOpportunityStore.MapReader(reader);
        Assert.Equal(expected, actual with { ScoringContext = null });
        if (withScoring) Assert.NotNull(actual.ScoringContext);
        else Assert.Null(actual.ScoringContext);
    }

}

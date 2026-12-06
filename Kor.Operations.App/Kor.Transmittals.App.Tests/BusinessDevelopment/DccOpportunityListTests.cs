using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Controls;
using Kor.Operations.App.BusinessDevelopment.Workspace;
using Kor.Operations.App.Crm;
using Kor.Operations.App.Opportunities;
using Kor.Opportunities.Core.Models;
using Kor.Opportunities.Core.Scoring;
using Kor.Opportunities.Data.Awards;
using Kor.Opportunities.Data.Crm;
using Kor.Opportunities.Data.Heartbeat;
using Kor.Opportunities.Data.Ingestion;
using Kor.Opportunities.Data.Ingestion.Scraping;
using Kor.Opportunities.Data.MajorProjects;
using Kor.Opportunities.Data.Observations;
using Kor.Opportunities.Data.Opportunities;
using Kor.Opportunities.Data.Sources;
using Moq;
using Xunit;

namespace Kor.Operations.App.Tests.BusinessDevelopment;

// Offline display/filter/sort checks using saved postings. No SQL, network or live source checks.
// Renders separately cover the realized cells; a future unseen source wording can escape both.
public sealed class DccOpportunityListTests
{
    internal static OpportunityRowView SavedRow(string prefix, long id, bool keepOpen = false)
    {
        var folder = Path.Combine(BdDirectorBuildersRegressionTests.RepoRoot(), "Kor.Opportunities.Data.Tests", "Fixtures", "Dcc");
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
        var entry = manifest.RootElement.EnumerateArray().Single(e => e.GetProperty("fixture").GetString()!
            .StartsWith(prefix, StringComparison.Ordinal));
        var result = MerxDccLiveDetailExtractor.ParseHtml(File.ReadAllText(Path.Combine(folder, entry.GetProperty("fixture").GetString()!)));
        DateTimeOffset? OpenDate(DateTimeOffset? date) => keepOpen && date <= DateTimeOffset.UtcNow ? DateTimeOffset.UtcNow.AddDays(30) : date;
        return new(new Opportunity
        {
            Id = id, OpportunityKey = "MERXDCC-" + entry.GetProperty("number").GetString(),
            Name = entry.GetProperty("title").GetString()!, BuyerName = "Defence Construction Canada",
            ProjectProvince = result.ProjectProvince, EstimatedValue = result.EstimatedValue,
            EstimatedValueText = result.EstimatedValueText, ConsultantRoute = result.ConsultantRoute,
            SecurityLevel = result.SecurityLevel, IsAdvanceNotice = result.IsAdvanceNotice,
            AnticipatedPostingText = result.AnticipatedPostingText, NoticeExpiryUtc = OpenDate(result.NoticeExpiryUtc),
            SubmissionDeadlineUtc = OpenDate(result.SubmissionDeadlineUtc),
        }) { Kind = OpportunityKind.Bid, FiledAtUtc = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero) };
    }

    internal static OpportunitiesViewModel ViewModel() => new(Mock.Of<IOpportunityStore>(), Mock.Of<IHeartbeatStore>(),
        Mock.Of<IOpportunityScoringService>(), Mock.Of<IIngestionRunStore>(), Mock.Of<IIngestionTriggerStore>(),
        Mock.Of<IOpportunitySourceStore>(), Mock.Of<IDeltekClientContextService>(), Mock.Of<ICrmEngagementStore>(),
        Mock.Of<ICrmActivityStore>(), Mock.Of<ICrmContactStore>(), Mock.Of<IOpportunityObservationStore>(),
        Mock.Of<IOpportunityInterestedFirmStore>(), Mock.Of<IPursuitGrabStore>());

    internal static void OnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { failure = e; } }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(45)), "DCC list check timed out.");
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Theory]
    [InlineData(19000000, "$19M")]
    [InlineData(1200000000, "$1.2B")]
    [InlineData(500000, "$500K")]
    [InlineData(12500000, "$12.5M")]
    [InlineData(500, "$500")]
    [InlineData(0, "$0")]
    public void NumericValuesUseCompactInvariantMoney(long value, string expected)
        => Assert.Equal(expected, new OpportunityRowView(new Opportunity { EstimatedValue = value }).EstimatedValueDisplay);

    [Theory]
    [InlineData("999.994", "$999.99")]
    [InlineData("999.995", "$1K")]
    [InlineData("1000", "$1K")]
    [InlineData("1000.01", "$1K")]
    [InlineData("999949", "$999.9K")]
    [InlineData("999950", "$1M")]
    [InlineData("999960", "$1M")]
    [InlineData("1000000", "$1M")]
    [InlineData("1000001", "$1M")]
    [InlineData("999949999", "$999.9M")]
    [InlineData("999950000", "$1B")]
    [InlineData("999960000", "$1B")]
    [InlineData("1000000000", "$1B")]
    [InlineData("1000000001", "$1B")]
    [InlineData("999949999999", "$999.9B")]
    [InlineData("999950000000", "$1T")]
    [InlineData("999960000000", "$1T")]
    [InlineData("1000000000000", "$1T")]
    [InlineData("1000000000001", "$1T")]
    [InlineData("1200000000000", "$1.2T")]
    public void CompactMoneyPromotesRoundedValuesAtEachUnitBoundary(string value, string expected)
        => Assert.Equal(expected, new OpportunityRowView(new Opportunity
        {
            EstimatedValue = decimal.Parse(value, CultureInfo.InvariantCulture),
        }).EstimatedValueDisplay);

    [Theory]
    [InlineData("CAD", "$1.2M")]
    [InlineData(" cad ", "$1.2M")]
    [InlineData("USD", "US$1.2M")]
    [InlineData(" usd ", "US$1.2M")]
    [InlineData("EUR", "EUR 1.2M")]
    public void NumericMoneyIdentifiesNonCadCurrencies(string currency, string expected)
        => Assert.Equal(expected, new OpportunityRowView(new Opportunity
        {
            EstimatedValue = 1_200_000m, EstimatedValueCurrency = currency,
        }).EstimatedValueDisplay);

    [Fact]
    public void NumericMoneyWithNullCurrencyUsesDefaultDollarPrefix()
        => Assert.Equal("$1.2M", new OpportunityRowView(new Opportunity
        {
            EstimatedValue = 1_200_000m, EstimatedValueCurrency = null!,
        }).EstimatedValueDisplay);

    [Theory]
    [InlineData("SNML2629", "Bid direct")]
    [InlineData("CN88357", "Join a design-build team")]
    [InlineData("APN_88280", "Through a contractor")]
    [InlineData("CX24SL03", "Contractors only")]
    public void SavedRoutesUsePlainWords(string fixture, string expected)
        => Assert.Equal(expected, SavedRow(fixture, 1).RouteDisplay);

    [Fact]
    public void UnknownsStayBlankAndPublishedValueTextTakesPrecedence()
    {
        var unknown = new OpportunityRowView(new Opportunity());
        Assert.Empty(unknown.EstimatedValueDisplay);
        Assert.Empty(unknown.RouteDisplay);
        Assert.Empty(unknown.DeadlineDisplay);
        Assert.Null(unknown.Model.SecurityLevel);
        Assert.Equal("$180M-$220M", SavedRow("APN_OT261001", 1).EstimatedValueDisplay);
        var regional = SavedRow("APN_ER26BD", 2);
        Assert.Null(regional.Model.EstimatedValue);
        Assert.Contains("Zone 3 – Western/Pacific: $6.25M", regional.EstimatedValueDisplay);
        Assert.Contains("Notice expires ", regional.DeadlineDisplay);
        Assert.Contains("Anticipated posting: Spring 2027", regional.DeadlineDisplay);
    }

    [Fact]
    public void ValueHeaderSortsNumericallyBiggestFirstThenReverses() => OnSta(() =>
    {
        var vm = ViewModel();
        var rows = new[] { SavedRow("SNML2629", 1), SavedRow("CN88357", 2), SavedRow("APN_OT261001", 3),
            new OpportunityRowView(new Opportunity { Id = 4 }) { Kind = OpportunityKind.Bid }, SavedRow("APN_ER26BD", 5) };
        foreach (var row in rows) vm.Opportunities.Add(row);
        vm.ConfigureHub(OpportunityHubSegment.Bids, "me", workFilter: OpportunityWorkFilter.All);
        var grid = new DataGrid { ItemsSource = vm.FilteredOpportunitiesView };
        var column = new DataGridTextColumn { Header = "Value", SortMemberPath = "Model.EstimatedValue" };
        grid.Columns.Add(column);
        OpportunityGridSorting.SortValueFirst(grid, new DataGridSortingEventArgs(column));
        Assert.Equal(ListSortDirection.Descending, column.SortDirection);
        Assert.Equal(new long[] { 3, 2, 1, 4, 5 }, grid.Items.Cast<OpportunityRowView>().Select(r => r.Id));
        vm.FilterText = "";
        vm.ConfigureHub(OpportunityHubSegment.Bids, "me", workFilter: OpportunityWorkFilter.All);
        Assert.Equal(new long[] { 3, 2, 1, 4, 5 }, grid.Items.Cast<OpportunityRowView>().Select(r => r.Id));
        OpportunityGridSorting.SortValueFirst(grid, new DataGridSortingEventArgs(column));
        Assert.Equal(new long[] { 4, 5, 1, 2, 3 }, grid.Items.Cast<OpportunityRowView>().Select(r => r.Id));
    });

    [Theory]
    [InlineData(OpportunityHubSegment.Signals, "Model.EstimatedValue")]
    [InlineData(OpportunityHubSegment.Bids, "Model.EstimatedValue")]
    [InlineData(OpportunityHubSegment.Mine, "Model.EstimatedValue")]
    [InlineData(OpportunityHubSegment.Signals, "Name")]
    [InlineData(OpportunityHubSegment.Bids, "Name")]
    [InlineData(OpportunityHubSegment.Mine, "Name")]
    public void ChangingSegmentRestoresItsOrderAfterAHeaderSort(OpportunityHubSegment target, string sortMember)
        => OnSta(() =>
        {
            var vm = ViewModel();
            var now = DateTimeOffset.UtcNow;
            foreach (var id in new long[] { 1, 2, 3 })
                vm.Opportunities.Add(new(new Opportunity
                {
                    Id = id, OpportunityKey = "MERXDCC-" + id, Name = "Office " + id,
                    EstimatedValue = id * 1000, OwnerStaffId = "me",
                    SubmissionDeadlineUtc = now.AddDays(id), UpdatedAtUtc = now.AddDays(-id),
                }) { Kind = OpportunityKind.Bid, FiledAtUtc = now.AddDays(-id) });
            vm.ConfigureHub(target == OpportunityHubSegment.Signals ? OpportunityHubSegment.Bids : OpportunityHubSegment.Signals,
                "me", source: OpportunitySourceFilter.DefenceDcc);
            var grid = new DataGrid { ItemsSource = vm.FilteredOpportunitiesView };
            var column = new DataGridTextColumn { SortMemberPath = sortMember };
            grid.Columns.Add(column);
            if (sortMember == "Model.EstimatedValue")
                OpportunityGridSorting.SortValueFirst(grid, new DataGridSortingEventArgs(column));
            else grid.Items.SortDescriptions.Add(new SortDescription(sortMember, ListSortDirection.Descending));
            Assert.Equal(new long[] { 3, 2, 1 }, grid.Items.Cast<OpportunityRowView>().Select(r => r.Id));
            vm.ConfigureHub(target, "me", source: OpportunitySourceFilter.DefenceDcc);
            Assert.Empty(vm.FilteredOpportunitiesView.SortDescriptions);
            Assert.Equal(new long[] { 1, 2, 3 }, grid.Items.Cast<OpportunityRowView>().Select(r => r.Id));
        });

    [Theory]
    [InlineData(OpportunityHubSegment.Signals)]
    [InlineData(OpportunityHubSegment.Bids)]
    [InlineData(OpportunityHubSegment.Mine)]
    public void DefenceFilterShowsOpenSavedRowsInEverySegmentAndAllWorkRevealsContractors(OpportunityHubSegment segment)
        => OnSta(() =>
        {
            var vm = ViewModel();
            var prefixes = new[] { "CN88357", "APN_OT261001", "APN_88280", "SNML2629", "WRO26SO1", "CX24SL03", "APN_ER26BD" };
            foreach (var prefix in prefixes) vm.Opportunities.Add(SavedRow(prefix, vm.Opportunities.Count + 1, keepOpen: true));
            var open = vm.Opportunities[0].Model;
            vm.Opportunities.Add(new(open with { Id = 8, ConsultantRoute = null, OwnerStaffId = "someone else" }) { Kind = OpportunityKind.Other });
            vm.Opportunities.Add(new(open with { Id = 9, OpportunityKey = "APC-9" }) { Kind = OpportunityKind.Bid });
            vm.Opportunities.Add(new(open with { Id = 10, Status = OpportunityStatus.Lost }) { Kind = OpportunityKind.Bid });
            vm.Opportunities.Add(new(open with { Id = 11, DismissedAtUtc = DateTimeOffset.UtcNow }) { Kind = OpportunityKind.Bid });
            vm.Opportunities.Add(new(open with { Id = 12, NoticeExpiryUtc = DateTimeOffset.UtcNow.AddDays(-1) }) { Kind = OpportunityKind.Bid });
            vm.Opportunities.Add(new(open with { Id = 13, IsAdvanceNotice = false, SubmissionDeadlineUtc = DateTimeOffset.UtcNow.AddDays(-1) }) { Kind = OpportunityKind.Bid });
            vm.ConfigureHub(segment, "me", source: OpportunitySourceFilter.DefenceDcc);
            Assert.Equal(new long[] { 1, 2, 3, 4, 5, 7, 8 }, vm.FilteredOpportunitiesView.Cast<OpportunityRowView>().Select(r => r.Id).Order());
            Assert.Equal(1, vm.MatchingSmallWorkCount);
            vm.ConfigureHub(segment, "me", workFilter: OpportunityWorkFilter.All, source: OpportunitySourceFilter.DefenceDcc);
            Assert.Equal(8, vm.VisibleHubCount);
            // Selecting a source leaves the user's other filters intact, with no snapshot/restore state.
            vm.ProvinceFilter = "QC";
            vm.ConfigureHub(segment, "me", source: OpportunitySourceFilter.DefenceDcc);
            Assert.Equal("QC", vm.ProvinceFilter);
            Assert.Equal(4, Assert.Single(vm.FilteredOpportunitiesView.Cast<OpportunityRowView>()).Id);
        });

    [Fact]
    public void DeepLinkRevealsRowOutsideSelectedSource() => OnSta(() =>
    {
        var vm = ViewModel();
        vm.Opportunities.Add(SavedRow("CN88357", 1, keepOpen: true));
        vm.Opportunities.Add(new(new Opportunity { Id = 2, OpportunityKey = "APC-2", Name = "Office building" }) { Kind = OpportunityKind.Bid });
        vm.ConfigureHub(OpportunityHubSegment.Signals, "me", source: OpportunitySourceFilter.DefenceDcc);
        Assert.True(vm.SelectById(2));
        Assert.Equal(OpportunitySourceFilter.All, vm.HubSource);
        Assert.Contains(vm.Selected, vm.FilteredOpportunitiesView.Cast<OpportunityRowView>());
    });

    [Fact]
    public async Task GrabDefenceFilterRetainsAvailabilityAndAllWorkRules()
    {
        var direct = SavedRow("CN88357", 1, true).Model;
        var contractor = SavedRow("CX24SL03", 2, true).Model;
        var store = new Mock<IOpportunityHubStore>();
        store.Setup(s => s.ListHubAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            new(direct, OpportunityKind.Bid, null, null), new(contractor, OpportunityKind.Bid, null, null),
            new(direct with { Id = 3, OwnerStaffId = "other" }, OpportunityKind.Bid, null, null),
            new(direct with { Id = 4, OpportunityKey = "APC-4" }, OpportunityKind.Bid, null, null)]);
        var vm = new BazaarViewModel(Mock.Of<IOpportunityStore>(), Mock.Of<IPursuitGrabStore>(), Mock.Of<IPursuitLifecycleStore>(), store.Object);
        foreach (var segment in Enum.GetValues<OpportunityHubSegment>())
        {
            vm.ConfigureHub(segment, null, source: OpportunitySourceFilter.DefenceDcc);
            await vm.LoadAsync(CancellationToken.None);
            Assert.Equal(1, Assert.Single(vm.Grabbable).Id);
            Assert.Equal(1, vm.MatchingSmallWorkCount);
            vm.ConfigureHub(segment, null, OpportunityWorkFilter.All, OpportunitySourceFilter.DefenceDcc);
            Assert.Equal(new long[] { 1, 2 }, vm.Grabbable.Select(r => r.Id).Order());
        }
    }
}

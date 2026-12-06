using Kor.Operations.App.BusinessDevelopment.Workspace;
using Kor.Operations.App.Opportunities;
using Kor.Opportunities.Core.Models;
using Kor.Opportunities.Data.Crm;
using Kor.Opportunities.Data.MajorProjects;
using Kor.Opportunities.Data.Opportunities;
using Moq;
using Xunit;

namespace Kor.Operations.App.Tests.BusinessDevelopment;

// Offline status selection, collection-view filtering, counts, deep links and Grab eligibility.
// No SQL or live UI input routing: a broken Status ComboBox binding could escape these checks.
public sealed class OpportunityHubStatusTests
{
    [Theory]
    [InlineData(OpportunityKind.Other, OpportunityStatus.Lost)]
    [InlineData(OpportunityKind.Other, OpportunityStatus.Won)]
    [InlineData(OpportunityKind.Application, OpportunityStatus.Lost)]
    [InlineData(OpportunityKind.Application, OpportunityStatus.Won)]
    public void SignalsHideClosedRowsByDefault(OpportunityKind kind, OpportunityStatus status)
        => Assert.False(OpportunityHubSelection.Matches(Row(1, kind, status), OpportunityHubSegment.Signals, "me"));

    [Theory]
    [InlineData(OpportunityKind.Bid, OpportunityStatus.Lost)]
    [InlineData(OpportunityKind.Bid, OpportunityStatus.Won)]
    [InlineData(OpportunityKind.Award, OpportunityStatus.Lost)]
    [InlineData(OpportunityKind.Award, OpportunityStatus.Won)]
    public void BidsKeepClosedRows(OpportunityKind kind, OpportunityStatus status)
        => DccOpportunityListTests.OnSta(() =>
        {
            var row = Row(1, kind, status);
            Assert.True(OpportunityHubSelection.Matches(row, OpportunityHubSegment.Bids, "me"));
            var vm = DccOpportunityListTests.ViewModel();
            vm.Opportunities.Add(row);
            vm.ConfigureHub(OpportunityHubSegment.Bids, "me", workFilter: OpportunityWorkFilter.All);
            Assert.Same(row, Assert.Single(vm.FilteredOpportunitiesView.Cast<OpportunityRowView>()));
        });

    [Theory]
    [InlineData(OpportunityKind.Other)]
    [InlineData(OpportunityKind.Application)]
    [InlineData(OpportunityKind.Bid)]
    [InlineData(OpportunityKind.Award)]
    public void MineKeepsOwnedRowsInEveryStatus(OpportunityKind kind)
        => DccOpportunityListTests.OnSta(() =>
        {
            var vm = DccOpportunityListTests.ViewModel();
            foreach (var status in Enum.GetValues<OpportunityStatus>())
            {
                var row = Row((int)status, kind, status, " ME ");
                Assert.True(OpportunityHubSelection.Matches(row, OpportunityHubSegment.Mine, "me"));
                vm.Opportunities.Add(row);
            }
            vm.Opportunities.Add(Row(99, kind, OpportunityStatus.Lost, "someoneelse"));
            vm.ConfigureHub(OpportunityHubSegment.Mine, "me");
            Assert.Equal(Enum.GetValues<OpportunityStatus>().Order(),
                vm.FilteredOpportunitiesView.Cast<OpportunityRowView>().Select(r => r.Model.Status).Order());
        });

    [Theory]
    [InlineData(OpportunityKind.Other, OpportunityStatus.Lost)]
    [InlineData(OpportunityKind.Other, OpportunityStatus.Won)]
    [InlineData(OpportunityKind.Application, OpportunityStatus.Lost)]
    [InlineData(OpportunityKind.Application, OpportunityStatus.Won)]
    public void ExplicitStatusRevealsOnlyThatStatusAndClearingRestoresOpenSignals(OpportunityKind kind, OpportunityStatus status)
        => DccOpportunityListTests.OnSta(() =>
        {
            var vm = DccOpportunityListTests.ViewModel();
            foreach (var candidateStatus in Enum.GetValues<OpportunityStatus>())
                vm.Opportunities.Add(Row((int)candidateStatus, kind, candidateStatus));
            vm.Opportunities.Add(new(new Opportunity { Id = 99, Status = status, DismissedAtUtc = DateTimeOffset.UtcNow }) { Kind = kind });
            vm.Opportunities.Add(Row(100, OpportunityKind.Bid, status));
            vm.ConfigureHub(OpportunityHubSegment.Signals, "me", workFilter: OpportunityWorkFilter.All);
            Assert.Null(vm.StatusFilter);
            Assert.Equal([1L, 4L, 5L], VisibleIds(vm));

            vm.StatusFilter = status;
            Assert.Equal([(long)status], VisibleIds(vm));
            vm.StatusFilter = null;
            Assert.Equal([1L, 4L, 5L], VisibleIds(vm));
            vm.StatusFilter = OpportunityStatus.New;
            Assert.Equal([1L], VisibleIds(vm));
        });

    [Fact]
    public void SmallWorkCountUsesTheSameStatusChoiceAsTheList()
        => DccOpportunityListTests.OnSta(() =>
        {
            var vm = DccOpportunityListTests.ViewModel();
            foreach (var status in new[] { OpportunityStatus.New, OpportunityStatus.Won, OpportunityStatus.Lost })
                vm.Opportunities.Add(new(new Opportunity { Id = (int)status, Status = status })
                    { Kind = OpportunityKind.Application, IsBigTicket = false });
            vm.ConfigureHub(OpportunityHubSegment.Signals, "me");
            Assert.Equal(0, vm.VisibleHubCount);
            Assert.Equal(1, vm.MatchingSmallWorkCount);
            vm.StatusFilter = OpportunityStatus.Lost;
            Assert.Equal(1, vm.MatchingSmallWorkCount);
            vm.ConfigureHub(OpportunityHubSegment.Signals, "me", workFilter: OpportunityWorkFilter.All);
            Assert.Equal([7L], VisibleIds(vm));
        });

    [Theory]
    [InlineData(OpportunityKind.Other, OpportunityStatus.Lost, false)]
    [InlineData(OpportunityKind.Other, OpportunityStatus.Won, true)]
    [InlineData(OpportunityKind.Application, OpportunityStatus.Lost, true)]
    [InlineData(OpportunityKind.Application, OpportunityStatus.Won, false)]
    public void DeepLinksStillRevealClosedSignals(OpportunityKind kind, OpportunityStatus status, bool byKey)
        => DccOpportunityListTests.OnSta(() =>
        {
            var vm = DccOpportunityListTests.ViewModel();
            var row = Row(1, kind, status);
            vm.Opportunities.Add(row);
            vm.ConfigureHub(OpportunityHubSegment.Mine, "me");
            vm.StatusFilter = OpportunityStatus.New;
            vm.FilterText = "no matching row";
            Assert.True(byKey ? vm.SelectByKey(row.OpportunityKey) : vm.SelectById(row.Id));
            Assert.Equal(OpportunityHubSegment.Signals, vm.HubSegment);
            Assert.Same(row, vm.Selected);
            Assert.Same(row, Assert.Single(vm.FilteredOpportunitiesView.Cast<OpportunityRowView>()));
        });

    [Theory]
    [InlineData(OpportunityKind.Other)]
    [InlineData(OpportunityKind.Application)]
    public async Task ToGrabKeepsOnlyUnownedNewSignals(OpportunityKind kind)
    {
        var hubStore = new Mock<IOpportunityHubStore>();
        var rows = Enum.GetValues<OpportunityStatus>().Select(s => Row((int)s, kind, s)).ToList();
        rows.Add(Row(99, kind, OpportunityStatus.New, "someoneelse"));
        rows.Add(new(new Opportunity { Id = 100, Status = OpportunityStatus.New, DismissedAtUtc = DateTimeOffset.UtcNow }) { Kind = kind });
        hubStore.Setup(s => s.ListHubAsync(It.IsAny<CancellationToken>())).ReturnsAsync(rows
            .Select(r => new OpportunityHubRecord(r.Model, r.Kind, null)).ToArray());
        var vm = new BazaarViewModel(Mock.Of<IOpportunityStore>(), Mock.Of<IPursuitGrabStore>(),
            Mock.Of<IPursuitLifecycleStore>(), hubStore.Object);
        vm.ConfigureHub(OpportunityHubSegment.Signals, null, OpportunityWorkFilter.All);
        await vm.LoadAsync(CancellationToken.None);
        Assert.Equal(1, Assert.Single(vm.Grabbable).Id);
    }

    private static long[] VisibleIds(OpportunitiesViewModel vm)
        => vm.FilteredOpportunitiesView.Cast<OpportunityRowView>().Select(r => r.Id).Order().ToArray();

    private static OpportunityRowView Row(long id, OpportunityKind kind, OpportunityStatus status, string? owner = null)
        => new(new Opportunity { Id = id, OpportunityKey = $"SIGNAL-{id}", Name = $"Lead {id}", Status = status, OwnerStaffId = owner }) { Kind = kind };
}

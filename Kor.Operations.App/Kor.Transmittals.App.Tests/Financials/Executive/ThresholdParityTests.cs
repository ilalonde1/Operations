#nullable enable
using AppFin = Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.Tests.Financials.Executive;

public sealed class ThresholdParityTests
{
    [Fact]
    public void BacklogDrilldown_AJobBilledPastItsFee_HasNoBacklog()
    {
        var snap = SyntheticSnapshot.WithProjects(("P-OVER", "Over", 100, 200, 10, 100, "CAD"), ("P-OPEN", "Open", 100, 40, 10, 100, "CAD"));

        var result = ExecutiveSummaryTestSupport.Build(snap);

        // Ian 21 Dec (#158121): the 100 billed past the fee is part of the total fee, so it does not reduce another job's backlog.
        var row = Assert.Single(ExecutiveSummaryTestSupport.Kpi(result, "Backlog").BacklogRows!);
        Assert.Equal(("P-OPEN", 60.0), (row.Wbs1, row.Backlog));
    }

    [Fact]
    public void BillingsDrilldown_IncludesNegativeFeeBilled()
    {
        var snap = SyntheticSnapshot.WithProjects(("P-CREDIT", "Credit", 100, -100, 10, 100, "CAD"));

        var result = ExecutiveSummaryTestSupport.Build(snap);

        Assert.Contains(ExecutiveSummaryTestSupport.Kpi(result, "Billings To Date").BillingsRows!, r => r.Wbs1 == "P-CREDIT" && r.FeeBilled < 0);
    }

    [Fact]
    public void Ar60KpiDrilldown_IncludesNegativeAgedBalance()
    {
        var deltek = SyntheticDeltekData.Default(arProjectRows: new[]
        {
            new AppFin.ArProjectOutstandingRow("P-CREDIT", "Credit", "PM", -100, 0, 0, 0, -100, null)
        });

        var result = ExecutiveSummaryTestSupport.Build(deltek: deltek);

        Assert.Contains(ExecutiveSummaryTestSupport.Kpi(result, "AR > 60 Days").ArOutstandingRows!, r => r.Wbs1 == "P-CREDIT");
    }

    [Fact]
    public void Ar60AlertDrilldown_IncludesNegativeAgedBalance()
    {
        var deltek = SyntheticDeltekData.Default(arProjectRows: new[]
        {
            new AppFin.ArProjectOutstandingRow("P-CREDIT", "Credit", "PM", -100, 0, 0, 0, -100, null)
        });

        var result = ExecutiveSummaryTestSupport.Build(deltek: deltek);

        Assert.Contains(ExecutiveSummaryTestSupport.Alert(result, "AR > 60 Days").ArOutstandingRows!, r => r.Wbs1 == "P-CREDIT");
    }
}

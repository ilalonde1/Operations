#nullable enable
using System.Linq;
using Kor.Operations.PMTools;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Item 2 of the leftovers (row 10464, 21 Dec): what the Fee Bands, Construction Type and YoY Trend tabs of Analytics show, read
/// off the screen's own rows. COVERS: every column of the three grids bar the dollars-per-hour ones, which are in
/// AppFigures.TableRates.cs with their rule. DOES NOT COVER: the XAML (a right figure under a wrong header).
/// </summary>
internal static partial class AppFigures
{
    internal const string Bands = "9 Analytics / Fee Bands / ", Types = "9 Analytics / Construction Type / ", Years = "9 Analytics / YoY Trend / ";

    internal static void AnalyticsTables(Figures f, HistoricalAnalyticsViewModel vm)
    {
        foreach (var r in vm.FeeBandRows)
        {
            var k = r.Band;
            f.Put(Bands + "Projects [n]", k, (double)r.ProjectCount);
            f.Put(Bands + "Total Fee [$]", k, r.TotalFee);
            f.Put(Bands + "Eng share [r]", k, r.EngPctCell ?? -1);
            f.Put(Bands + "Draft share [r]", k, r.DraftPctCell ?? -1);
            f.Put(Bands + "Billable % [r]", k, r.WeightedBillablePct);
            f.Put(Bands + "Overhead share of hours [r]", k, r.AvgOverheadRatio);
            f.Put(Bands + "Sub % of fee [r]", k, r.AvgSubPct);
            f.Put(Bands + "AR outstanding [$]", k, r.TotalArOutstanding);
            f.Put(Bands + "Budget accuracy, KOR method [r]", k, r.BudgetAccuracyPct);
            f.Put(Bands + "Accuracy sample [n]", k, (double)r.ClosedProjectCount);
        }
        foreach (var r in vm.ConstructionTypeRows)
        {
            var k = r.ConstructionType.ToUpperInvariant();
            f.Put(Types + "Projects [n]", k, (double)r.ProjectCount);
            f.Put(Types + "Total Fee [$]", k, r.TotalFee);
            f.Put(Types + "Eng share [r]", k, r.EngPctCell ?? -1);
            f.Put(Types + "Draft share [r]", k, r.DraftPctCell ?? -1);
            f.Put(Types + "Sub % of fee [r]", k, r.AvgSubPct);
            f.Put(Types + "AR outstanding [$]", k, r.TotalArOutstanding);
            f.Put(Types + "Budget accuracy, KOR method [r]", k, r.BudgetAccuracyPct);
            f.Put(Types + "Accuracy sample [n]", k, (double)r.ClosedProjectCount);
        }
        foreach (var r in vm.YearTrendRows)
        {
            var k = r.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
            f.Put(Years + "Projects [n]", k, (double)r.ProjectCount);
            f.Put(Years + "Total Fee [$]", k, r.TotalFee);
            f.Put(Years + "Average fee [$]", k, r.AvgFee);
            f.Put(Years + "Fee on active jobs [r]", k, r.ActiveFeePct);
            f.Put(Years + "Eng share [r]", k, r.EngPctCell ?? -1);
            f.Put(Years + "Draft share [r]", k, r.DraftPctCell ?? -1);
            f.Put(Years + "Billable % [r]", k, r.WeightedBillablePct);
            f.Put(Years + "Overhead share of hours [r]", k, r.WeightedOverheadRatio);
            f.Put(Years + "Sub % of fee [r]", k, r.AvgSubPct);
            f.Put(Years + "AR outstanding [$]", k, r.TotalArOutstanding);
            f.Put(Years + "Firm billable % [r]", k, r.FirmBillablePct ?? -1);
        }
    }
}

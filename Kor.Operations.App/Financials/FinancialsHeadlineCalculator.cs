#nullable enable
using System.Collections.Generic;
using static Kor.Operations.Core.MathHelpers;

namespace Kor.Operations.Financials;

internal static class FinancialsHeadlineCalculator
{
    // No-arg overload preserved for callers/tests that don't carry an FX rate.
    internal static FinancialsHeadlineKpis Compute(List<FinancialsProjectRow> rows)
        => Compute(rows, usdToCadRate: 1.0);

    // FX-aware: USA-org rows are converted to CAD-equivalent before summing into firmwide KPIs.
    // GFA, hours, and budgets are currency-agnostic and roll up unchanged.
    // productionHeadcount (A6): the people who logged production time lately, counted from Deltek (JobActivitySet); 0 = not read.
    internal static FinancialsHeadlineKpis Compute(List<FinancialsProjectRow> rows, double usdToCadRate, int productionHeadcount = 0)
    {
        var hoursLeft = 0.0;
        var hoursOver = 0.0;
        var jobsWithHoursLeft = 0;
        var jobsOverHours = 0;
        var jobsWithNoBudget = 0;
        var kinds = new int[5];
        var totalFees = 0.0;
        var totalFeeBilled = 0.0;
        var totalUnpostedFeeBilled = 0.0;
        var totalGfa = 0.0;
        var hoursSpent = 0.0;
        var hoursBudgeted = 0.0;
        var feeWhereGfa = 0.0;
        var gfaWhereGfa = 0.0;

        foreach (var r in rows)
        {
            var fx = OrgFx.IsUsaOrg(r.Org) ? usdToCadRate : 1.0;
            totalFees += r.TotalFee * fx;
            totalFeeBilled += r.FeeBilled * fx;
            totalUnpostedFeeBilled += r.UnpostedFeeBilled * fx;
            totalGfa += r.Gfa;
            hoursSpent += r.EngHrs + r.DraftHrs;
            hoursBudgeted += r.DraftBudget + r.EngBudget;
            // A11: hours left on the jobs under budget and hours over on the others are two figures; their net hides both.
            // A job with no budget is in neither (lead, 21 Dec: the net also took off 4,326 h spent on jobs with no budget); it is counted.
            var left = (r.DraftBudget + r.EngBudget) - (r.EngHrs + r.DraftHrs);
            if (r.DraftBudget + r.EngBudget <= 0) jobsWithNoBudget++;
            else if (left > 0) { hoursLeft += left; jobsWithHoursLeft++; }
            else if (left < 0) { hoursOver -= left; jobsOverHours++; }
            kinds[(int)ActiveJobKinds.Of(r.Stage, r.ChargeType)]++;
            if (r.Gfa > 0)
            {
                feeWhereGfa += r.TotalFee * fx;
                gfaWhereGfa += r.Gfa;
            }
        }

        // Backlog reflects current invoicing state, not just posted state.
        // FeeBilled (months Deltek has posted) + UnpostedFeeBilled (months it has not) is every invoice, once (BillingSql).
        var totalUnbilled = totalFees - (totalFeeBilled + totalUnpostedFeeBilled);
        var percentFeeUnbilled = SafeDiv(totalUnbilled, totalFees);
        var avgFeePerFt2 = gfaWhereGfa > 0 ? (feeWhereGfa / gfaWhereGfa) : 0.0;
        var hoursRemaining = hoursBudgeted - hoursSpent;
        var percentHoursSpent = SafeDiv(hoursSpent, hoursBudgeted);
        var teamDaysRemaining = productionHeadcount > 0 ? (hoursLeft - hoursOver) / AnalyticsThresholds.HoursPerDay / productionHeadcount : 0.0;

        return new FinancialsHeadlineKpis
        {
            Projects = rows.Count,
            TotalFees = totalFees,
            TotalFeeBilled = totalFeeBilled,
            TotalUnpostedFeeBilled = totalUnpostedFeeBilled,
            TotalGfa = totalGfa,
            HoursSpent = hoursSpent,
            HoursBudgeted = hoursBudgeted,
            TotalUnbilled = totalUnbilled,
            PercentFeeUnbilled = percentFeeUnbilled,
            AvgFeePerFt2 = avgFeePerFt2,
            HoursRemaining = hoursRemaining,
            PercentHoursSpent = percentHoursSpent,
            TeamDaysRemaining = teamDaysRemaining,
            ProductionHeadcount = productionHeadcount,
            HoursLeft = hoursLeft,
            HoursOver = hoursOver,
            JobsWithHoursLeft = jobsWithHoursLeft,
            JobsOverHours = jobsOverHours,
            JobsWithNoBudget = jobsWithNoBudget,
            WonProjects = kinds[(int)ActiveJobKind.Won],
            InPursuitProjects = kinds[(int)ActiveJobKind.InPursuit],
            PromotionalProjects = kinds[(int)ActiveJobKind.Promotional],
            OverheadProjects = kinds[(int)ActiveJobKind.Overhead],
            OtherProjects = kinds[(int)ActiveJobKind.Other],
        };
    }
}

public sealed class FinancialsHeadlineKpis
{
    public int Projects { get; set; }
    public double TotalFees { get; set; }
    public double TotalFeeBilled { get; set; }
    public double TotalUnpostedFeeBilled { get; set; }
    public double TotalFeeBilledWithUnposted => TotalFeeBilled + TotalUnpostedFeeBilled;
    public bool   HasUnpostedBilling => TotalUnpostedFeeBilled > AnalyticsThresholds.RoundingDollarFloor;
    public double TotalGfa { get; set; }
    public double HoursSpent { get; set; }
    public double HoursBudgeted { get; set; }
    public double TotalUnbilled { get; set; }
    public double PercentFeeUnbilled { get; set; }
    public double AvgFeePerFt2 { get; set; }
    public double HoursRemaining { get; set; }
    public double PercentHoursSpent { get; set; }
    public double TeamDaysRemaining { get; set; }
    /// <summary>A6: people with engineering, drafting or checking time in the last 12 weeks, from Deltek; 0 = not read.</summary>
    public int ProductionHeadcount { get; set; }
    public string TeamDaysText => ProductionHeadcount > 0 ? TeamDaysRemaining.ToString("N2", System.Globalization.CultureInfo.CurrentCulture) : "\u2014";
    public string TeamDaysNote => ProductionHeadcount > 0
        ? $"at {ProductionHeadcount:N0} people with production time in the last {JobActivitySet.HeadcountWeeks} weeks"
        : "no production time read from Deltek";
    /// <summary>A11: budget hours not yet used, on the jobs under their budget.</summary>
    public double HoursLeft { get; set; }
    /// <summary>A11: hours past the budget, on the jobs over it.</summary>
    public double HoursOver { get; set; }
    public int JobsWithHoursLeft { get; set; }
    public int JobsOverHours { get; set; }
    /// <summary>Jobs with no hours budget: in neither figure, whatever hours they hold.</summary>
    public int JobsWithNoBudget { get; set; }
    public string HoursLeftText => HoursLeft.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) + " left";
    public string HoursOverText => HoursOver.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) + " over";
    public string HoursLeftOverNote => $"left on {JobsWithHoursLeft:N0} jobs, over on {JobsOverHours:N0}; {JobsWithNoBudget:N0} jobs have no budget and are in neither";
    // A4: what the count of active jobs holds, by Deltek's stage and charge type.
    public int WonProjects { get; set; }
    public int InPursuitProjects { get; set; }
    public int PromotionalProjects { get; set; }
    public int OverheadProjects { get; set; }
    public int OtherProjects { get; set; }
    public string ProjectsSplitText => $"{WonProjects:N0} won, {InPursuitProjects:N0} in pursuit, {PromotionalProjects:N0} promotional, {OverheadProjects:N0} overhead"
        + (OtherProjects > 0 ? $", {OtherProjects:N0} other" : "");
}

/// <summary>A4: what an active job in Deltek is. "Active" there is a status; 181 of the 781 active jobs on 21 Dec 2026 were
/// pursuits with no fee, time or invoice, and 128 promotional.</summary>
public enum ActiveJobKind { Won, InPursuit, Promotional, Overhead, Other }

public static class ActiveJobKinds
{
    /// <summary>PR.ChargeType P = promotional, H = overhead; otherwise PR.Stage: InPursuit, or ~WDEF~ ("Won" in
    /// CFGProjectStageDescriptions). Anything else is counted as other and shown, never folded into won.</summary>
    public static ActiveJobKind Of(string? stage, string? chargeType)
    {
        var c = (chargeType ?? "").Trim();
        var s = (stage ?? "").Trim();
        if (c.Equals("P", System.StringComparison.OrdinalIgnoreCase)) return ActiveJobKind.Promotional;
        if (c.Equals("H", System.StringComparison.OrdinalIgnoreCase)) return ActiveJobKind.Overhead;
        if (s.Equals("InPursuit", System.StringComparison.OrdinalIgnoreCase)) return ActiveJobKind.InPursuit;
        return s.Equals("~WDEF~", System.StringComparison.OrdinalIgnoreCase) ? ActiveJobKind.Won : ActiveJobKind.Other;
    }
}

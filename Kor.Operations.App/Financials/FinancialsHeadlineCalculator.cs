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
        var perJob = new List<(double Budget, double Hours)>(rows.Count);
        var hoursSpentOnBudgetedJobs = 0.0;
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
            // A11, and round 3 (C5, Q4): the one rule, HoursLeftOver: hours left and hours over are two figures, a job with no budget is in neither.
            perJob.Add((r.DraftBudget + r.EngBudget, r.EngHrs + r.DraftHrs));
            // Q5: the share of the budget spent is over the jobs that have one (487 jobs with no budget held 4,326 h on 21 Dec 2026).
            if (r.DraftBudget + r.EngBudget > 0) hoursSpentOnBudgetedJobs += r.EngHrs + r.DraftHrs;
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
        var percentHoursSpent = SafeDiv(hoursSpentOnBudgetedJobs, hoursBudgeted);
        var hours = HoursLeftOver.Total(perJob);
        // C5: hours left only. An overrun on one job is not capacity taken off another (it read 248 days where the hours left give 482).
        var teamDaysRemaining = productionHeadcount > 0 ? hours.Left / AnalyticsThresholds.HoursPerDay / productionHeadcount : 0.0;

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
            HoursLeft = hours.Left,
            HoursOver = hours.Over,
            JobsWithHoursLeft = hours.JobsLeft,
            JobsOverHours = hours.JobsOver,
            JobsWithNoBudget = hours.JobsNoBudget,
            HoursSpentOnBudgetedJobs = hoursSpentOnBudgetedJobs,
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
    public string PercentFeeUnbilledText => PercentText.Share(PercentFeeUnbilled, TotalFees);
    public double AvgFeePerFt2 { get; set; }
    public double HoursRemaining { get; set; }
    /// <summary>Q5: engineering plus drafting hours on the jobs that have a budget, over those budgets.</summary>
    public double PercentHoursSpent { get; set; }
    public string PercentHoursSpentText => PercentText.Share(PercentHoursSpent, HoursBudgeted);
    /// <summary>The hours of <see cref="PercentHoursSpent"/>: engineering plus drafting, on the jobs that have a budget.</summary>
    public double HoursSpentOnBudgetedJobs { get; set; }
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
    /// <summary>Q7: says what is counted (the two disciplines together), since "over" here is not the engineering-only count of the Executive Summary and PM Capacity.</summary>
    public string HoursLeftOverNote => OverBudgetNames.EngineeringPlusDrafting + ": " + new HoursLeftOver(HoursLeft, HoursOver, JobsWithHoursLeft, JobsOverHours, JobsWithNoBudget).Note();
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

/// <summary>
/// One rule for hours against a budget, on every screen that totals them (round 3, C5, Q4; 21 Dec 2026): the hours left on the
/// jobs under their budget and the hours over on the jobs past it are two figures, never netted, since one job's overrun gives
/// no hours back to another; a job with no budget is in neither, whatever hours it holds, and is counted beside them.
/// Used by the Overview headline (engineering plus drafting together), PM Capacity (each discipline) and the rows and
/// workbooks of PM Capacity and the Workload Meeting (one job's remaining hours).
/// </summary>
public readonly record struct HoursLeftOver(double Left, double Over, int JobsLeft, int JobsOver, int JobsNoBudget)
{
    public const string NoBudgetText = "no budget";

    public static HoursLeftOver Total(IEnumerable<(double Budget, double Hours)> jobs)
    {
        double left = 0, over = 0;
        int jobsLeft = 0, jobsOver = 0, none = 0;
        foreach (var (budget, hours) in jobs)
        {
            var remaining = budget - hours;
            if (budget <= 0) none++;
            else if (remaining > 0) { left += remaining; jobsLeft++; }
            else if (remaining < 0) { over -= remaining; jobsOver++; }
        }
        return new HoursLeftOver(left, over, jobsLeft, jobsOver, none);
    }

    /// <summary>The line under the two figures. <paramref name="budgetName"/>: "engineering", "drafting", or empty for the two together.</summary>
    public string Note(string budgetName = "")
        => $"left on {JobsLeft:N0} job{(JobsLeft == 1 ? "" : "s")}, over on {JobsOver:N0}; {JobsNoBudget:N0} job{(JobsNoBudget == 1 ? " has" : "s have")} no "
           + $"{(budgetName.Length > 0 ? budgetName + " " : "")}budget and {(JobsNoBudget == 1 ? "is" : "are")} in neither";

    /// <summary>One job's remaining hours as shown in a row: budget less hours (negative = over), or "no budget".</summary>
    public static string RemainingText(double budget, double hours)
        => budget > 0 ? (budget - hours).ToString("N1", System.Globalization.CultureInfo.CurrentCulture) : NoBudgetText;
}

/// <summary>What an "over budget" count counts, in the words every screen uses for it (round 3, Q7): the same name, the same count.</summary>
public static class OverBudgetNames
{
    /// <summary>Jobs whose engineering hours are past the engineering budget (Executive Summary, PM Capacity "Over Eng Budget").</summary>
    public const string Engineering = "over the engineering hours budget";
    /// <summary>Jobs whose engineering plus drafting hours are past the two budgets together (the Overview's hours left and over).</summary>
    public const string EngineeringPlusDrafting = "engineering plus drafting";
    /// <summary>Item 7 (row 10464): the title a tile or alert shows. "Projects Over Budget" counts jobs over the ENGINEERING HOURS budget,
    /// and the tile said only "Projects Over Budget 87"; the Overview and PM Capacity already name the budget. The data title is
    /// unchanged (the drill, the proof and the dictionary key on it).</summary>
    public static string ShownTitle(string title) => title == "Projects Over Budget" ? "Projects Over Budget (engineering hours)" : title;
}

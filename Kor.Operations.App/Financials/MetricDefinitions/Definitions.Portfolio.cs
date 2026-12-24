#nullable enable
using System.Collections.Generic;

namespace Kor.Operations.Financials;

internal static partial class FinancialMetricDefinitions
{
    private static void AddPortfolioMetrics(Dictionary<string, FinancialMetricDefinition> d)
    {
        // Section tooltips (UI-only): executive-grade definitions.
        d["PortfolioDeliveryHealth"] = new FinancialMetricDefinition
        {
            Key = "PortfolioDeliveryHealth",
            DisplayName = "Portfolio Delivery Health",
            Description =
                "WHAT:\n" +
                "Real-time view of delivery risk across active projects.\n\n" +
                "WHY IT MATTERS:\n" +
                "Helps leadership prioritize intervention before issues become financial losses.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Groups the projects shown by Delivery Risk level. A project with no hours budget is not rated: it is left out of the groups and of the total they are shares of, and stated beside them.",
            Formula = ""
        };
        d["PortfolioRiskExposure"] = new FinancialMetricDefinition
        {
            Key = "PortfolioRiskExposure",
            DisplayName = "Portfolio Risk Exposure",
            Description =
                "WHAT:\n" +
                "Total fee currently associated with projects flagged as Critical.\n\n" +
                "WHY IT MATTERS:\n" +
                "Represents financial exposure requiring leadership attention.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Sums the total fee (fixed fee + hourly work, plus anything billed past those two) of the projects shown whose Delivery Risk is Critical, USA projects at the USD to CAD rate.",
            Formula = ""
        };
        d["PortfolioTrend"] = new FinancialMetricDefinition
        {
            Key = "PortfolioTrend",
            DisplayName = "Portfolio Trend",
            Description =
                "WHAT:\n" +
                "Week-to-week view of how delivery risk is shifting across the portfolio.\n\n" +
                "WHY IT MATTERS:\n" +
                "Reveals whether pressure is systemic or improving over time.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Uses weekly snapshots (the last one in each week) of three groups: High Confidence or Watch, At Risk, and Critical. Watch is counted with High Confidence in this series; the four-level counts on screen are today's only. " + PortfolioTrendPoint.RuleChangeNote,
            Formula = ""
        };
        d["RiskDrivers"] = new FinancialMetricDefinition
        {
            Key = "RiskDrivers",
            DisplayName = "Risk Drivers",
            Description =
                "WHAT:\n" +
                "The main factors pushing a project toward higher delivery risk.\n\n" +
                "WHY IT MATTERS:\n" +
                "Focuses action on the specific levers that reduce exposure.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Summarizes signals from fee, billing, backlog, and hours.",
            Formula = ""
        };
        d["DeliveryTrend"] = new FinancialMetricDefinition
        {
            Key = "DeliveryTrend",
            DisplayName = "Delivery Trend",
            Description =
                "WHAT:\n" +
                "Direction of change in a project's delivery risk over recent snapshots.\n\n" +
                "WHY IT MATTERS:\n" +
                "Confirms whether corrective action is working.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Compares recent snapshot levels to show improvement or deterioration.",
            Formula = ""
        };
        d["HealthIndicators"] = new FinancialMetricDefinition
        {
            Key = "HealthIndicators",
            DisplayName = "Health Indicators",
            Description =
                "WHAT:\n" +
                "Automated flags that highlight financial and execution health.\n\n" +
                "WHY IT MATTERS:\n" +
                "Standardizes review and reduces missed risk.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Applies fee, billing, and hours signals to produce indicator flags.",
            Formula = ""
        };
        d["BurnRisk"] = new FinancialMetricDefinition
        {
            Key = "BurnRisk",
            DisplayName = "Burn Risk",
            Description =
                "WHAT:\n" +
                "Flag that hours are being used faster than the job is being billed.\n\n" +
                "WHY IT MATTERS:\n" +
                "Early warning of margin compression and budget overrun.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                $"Shows when hours used % (engineering + drafting hours ÷ their budget) is more than {AnalyticsThresholds.DeliveryGapThreshold * 100:0} points ahead of billed % (including invoices issued but not yet posted): the same gap at which Delivery Risk reads At Risk or Critical. A project with no hours budget is not flagged.",
            Formula = ""
        };

        d["ProjectMultiplier"] = new FinancialMetricDefinition
        {
            Key = "ProjectMultiplier",
            DisplayName = "Project Multiplier",
            Description =
                "WHAT:\n" +
                "How many dollars of fee we billed for every dollar of staff time spent on the project.\n\n" +
                "WHY IT MATTERS:\n" +
                // P3 (round 2): what it is, and nothing about profit. It said under 2.0 "isn't even covering the labor cost" of a job that
                // billed 1.66 times its labour, and 2.0-3.0 "no real profit" of a job with a 6% margin.
                "Billed fee over direct labour cost: 1.66 means $1.66 was billed for each $1.00 of staff time on the job. Overhead and supplier costs still come out of what was billed, so the multiplier alone does not say whether a job made or lost money: the Margin and Profit columns on the same row do. The badge colours are bands of the multiplier, nothing more:\n" +
                "  • <2.0 (red badge)\n" +
                "  • 2.0–3.0 (amber badge)\n" +
                "  • ≥3.0 (green badge)\n" +
                // D96 (third review, 23 Dec): the formula is the same; the period and the jobs are not, so the two do not add up to each other.
                "The Net Multiplier on the Executive Summary has the same form and another basis: that one is the firm's invoices over its direct labor in the trailing twelve months, every client job; this one is the job's invoices to date over its direct labor to date. So the projects' multipliers do not average to it.\n\n" +
                "PAIRS WITH:\n" +
                "Multiplier is the LABOR lens (does not subtract overhead). The Margin and Profit columns on the same row are the OVERHEAD-INCLUSIVE lens. A project with Multiplier 2.8 (labor-decent) can show a negative Margin once overhead is allocated; both readings are simultaneously true.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Fee Billed (with unposted) divided by Direct Labor Cost. Direct Labor Cost is the sum of staff time charged to the project on time codes 10 to 60 (engineering, drafting, checking, inspection, document preparation, general). Labor before January 2019, when the timesheets begin, is the total Deltek posted. Admin (70) and Non-Billable (80) are firm overhead and excluded, as they are in the firm-wide Net Multiplier.\n" +
                "Shows '—' (no badge) when the project has no booked labor yet — avoids meaningless infinities on inception-stage projects.",
            Formula = "ProjectMultiplier = FeeBilledWithUnposted ÷ (EngLaborCost + DraftLaborCost + InspLaborCost + DocPrepLaborCost + GenLaborCost + EarlierLaborCost)"
        };

        d["ProjectMargin"] = new FinancialMetricDefinition
        {
            Key = "ProjectMargin",
            DisplayName = "Project Net Margin",
            Description =
                "WHAT:\n" +
                "Per-project NET margin percent: bottom-line profit as a fraction of the fee billed, after subtracting direct labor, supplier invoices on the project, and allocated firm overhead.\n\n" +
                "WHY IT MATTERS:\n" +
                "Unlike Multiplier (which is labor-only and benchmarked against 3.0), this takes every cost off: it is an estimate, not a figure from the P&L, because overhead is not booked to jobs: each job is given a share of it, worked out from its labor cost. Industry-typical AEC net margin: 10% healthy, 0-10% mediocre (the project paid its bills but produced little firm profit), <0% loss (the project did not cover its allocated share of overhead).\n\n" +
                "Read alongside Multiplier: a Multiplier of exactly the firm's overhead break-even point (1 plus the overhead rate, e.g. 2.65 at a rate of 1.65) corresponds to about 0% Net Margin. That is before supplier costs: a project with those needs a higher Multiplier to have a positive Net Margin.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Profit dollars (see Project Net Profit) divided by the fee billed (invoices not yet posted included). The overhead share is the job's direct labor cost times the firm's overhead rate, one rate for the whole firm (1.65 unless set otherwise).\n\n" + FinancialCaveats.AssumeSupplierCostOnJobs + "\n\n" + FinancialCaveats.AssumeOverheadRate,
            Formula = "ProjectNetMargin = (FeeBilledWithUnposted - TotalDirectLaborCost - SupplierCosts - (TotalDirectLaborCost * OverheadRate)) / FeeBilledWithUnposted"
        };

        d["ProjectProfit"] = new FinancialMetricDefinition
        {
            Key = "ProjectProfit",
            DisplayName = "Project Net Profit",
            Description =
                "WHAT:\n" +
                "Per-project NET profit dollars: bottom-line dollars after subtracting direct labor, supplier invoices on the project, and allocated firm overhead from the fee billed.\n\n" +
                "WHY IT MATTERS:\n" +
                "This is the dollar version of Project Net Margin. Negative means the project lost the firm money once its share of overhead is subtracted, even when the labor-only Multiplier looks healthy. Sum across the active portfolio approximates the firm's contribution to bottom-line profit from the active book; the residual difference vs. firmwide Net Income is timing (posted vs. unposted) and lifetime-vs-active scope.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "The fee billed (invoices not yet posted included) minus direct labor cost, minus supplier costs (supplier invoices and staff expense claims on the project, from the ledgers), minus its share of overhead (direct labor cost times the firm's overhead rate, one rate for the whole firm, 1.65 unless set otherwise).\n\n" + FinancialCaveats.AssumeSupplierCostOnJobs + "\n\n" + FinancialCaveats.AssumeOverheadRate,
            Formula = "ProjectNetProfit = FeeBilledWithUnposted - TotalDirectLaborCost - SupplierCosts - (TotalDirectLaborCost * OverheadRate)"
        };
    }
}

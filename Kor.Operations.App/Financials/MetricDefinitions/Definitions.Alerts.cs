#nullable enable
using System.Collections.Generic;

namespace Kor.Operations.Financials;

internal static partial class FinancialMetricDefinitions
{
    private static void AddAlertMetrics(Dictionary<string, FinancialMetricDefinition> d)
    {
        d["Alert_ArOver60"] = new FinancialMetricDefinition
        {
            Key = "Alert_ArOver60",
            DisplayName = "Alert: AR > 60 Days",
            Description =
                "WHAT:\n" +
                "Alert when open AR more than 60 days old exists.\n\n" +
                "WHY IT MATTERS:\n" +
                "Signals elevated collection risk and potential dispute/billing-cycle issues.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Checks whether AR aged 61-90 plus 90+, every job, is greater than zero. Days are counted from the invoice date: no open invoice in Deltek has a due date (one that had would be counted from it).",
            Formula = "Trigger when SUM(AR where age>60 days) > 0"
        };
        d["Alert_ProjectsOverBudget"] = new FinancialMetricDefinition
        {
            Key = "Alert_ProjectsOverBudget",
            DisplayName = "Alert: Projects Over Budget (engineering hours)",
            Description =
                "WHAT:\n" +
                "Alert when one or more projects have negative remaining engineering hours.\n\n" +
                "WHY IT MATTERS:\n" +
                "Flags immediate delivery budget overrun risk.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "Triggers when any project has spent more engineering hours than its engineering budget.",
            Formula = "Trigger when COUNT(projects with EngBudget-EngHrs<0) > 0"
        };
        d["Alert_BacklogDeclining"] = new FinancialMetricDefinition
        {
            Key = "Alert_BacklogDeclining",
            DisplayName = "Alert: Backlog Trend",
            Description =
                "WHAT:\n" +
                "A place kept for a warning that the backlog is falling. It is not measured yet, and the alert says so on every load.\n\n" +
                "WHY IT MATTERS:\n" +
                "A falling backlog would mean less work left to bill.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "It is not calculated: this window does not yet compare the backlog with earlier weeks. Its drill lists the jobs behind the Backlog tile.",
            Formula = "Not calculated (the backlog is not yet compared with earlier weeks)"
        };
        d["Alert_BillingLaggingBurn"] = new FinancialMetricDefinition
        {
            Key = "Alert_BillingLaggingBurn",
            DisplayName = "Alert: Billing Lagging Burn",
            Description =
                "WHAT:\n" +
                "Alert when delivery burn materially outpaces fee billed percentage.\n\n" +
                "WHY IT MATTERS:\n" +
                "Shows potential margin and cash timing risk from delayed billing relative to effort consumed.\n\n" +
                "HOW IT IS CALCULATED:\n" +
                "At portfolio level, triggers when the share of hours spent is 15 percentage points or more ahead of the share of fee billed, and at least 60% of the hours are spent.",
            Formula = "Trigger when (BurnPct - BilledPct) >= 0.15 AND BurnPct >= 0.60"
        };
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// Class check C4 (board row 10469, office rule 11): EVERY QUERY RETURNS ONE ROW PER KEY IT CLAIMS. This half is the
/// ENUMERATION. It scans the source of every Financials / Collections / Executive / PM-tools data file for the methods
/// that run SQL (a line setting <c>CommandText</c> or building a <c>new SqlCommand(</c> / <c>new OdbcCommand(</c>) and asserts
/// that set EQUALS <see cref="Registry"/>, where each method is filed with the key it claims and how the class check
/// reaches it: LIVE (OneRowPerKeyLiveTests, by key kind), OFFLINE (a named test over the production row-shaping code), or
/// NOT REACHED (and why). A new SQL-running method fails this test until someone files it. It also holds, as a known
/// list, the latent master-row joins (WBS2 blank, WBS3 not held) that Deltek's data cannot make fail today, and the
/// OFFLINE client roll-up check (D11) over synthetic duplicate rows.
///
/// COMPARES: the set of SQL-running methods found in the scanned folders against the registry, both ways (a removed
/// method fails too). DOES NOT COMPARE: whether a registry entry's key or coverage is right (a person files it), SQL
/// run through a helper in another folder, a query string built in one method and run in another (filed under the
/// method that runs it), or local functions (filed under their enclosing method). Same-class fault it would NOT catch:
/// a filed method whose SQL later gains a fan-out join (that is the live half's job, and only where Deltek holds a
/// duplicate today), or a query filed "no key" that is later made to claim one.
/// </summary>
public sealed class OneRowPerKeyQueryRegistryTests
{
    /// <summary>Folders scanned, relative to the repo root (bin/obj skipped).</summary>
    internal static readonly string[] ScannedFolders =
    {
        "Kor.Operations.App/Financials",
        "Kor.Operations.App/PMTools",
        "Kor.Operations.Business",
        "Kor.Operations.Mcp/Collections",
        "Kor.Operations.Mcp/Alerts",
    };

    private static readonly Regex SqlSite = new(@"CommandText\s*=|new\s+SqlCommand\s*\(|new\s+OdbcCommand\s*\(", RegexOptions.CultureInvariant);

    private static readonly Regex MethodDecl = new(
        @"^\s*(?:(?:public|private|internal|protected|static|async|override|sealed|virtual|unsafe|extern|new)\s+)+[\w<>\[\],\.\?\s\(\)]*?\b(?<name>\w+)\s*(?:<[^>()]*>)?\s*\((?![^)]*\)\s*;)",
        RegexOptions.CultureInvariant);

    private static readonly Regex SplitDeclName = new(@"^\s*(?<name>[A-Z]\w*)\s*\(", RegexOptions.CultureInvariant);
    private static readonly Regex SplitDeclHead = new(
        @"^\s*(?:(?:public|private|internal|protected|static|async)\s+)+[^;{}=]*[^;{}=,\s]\s*$", RegexOptions.CultureInvariant);

    /// <summary>Coverage kinds. LIVE:&lt;key kind&gt; = a test in OneRowPerKeyLiveTests; OFFLINE:&lt;test&gt;; NOKEY:&lt;why&gt;;
    /// NOTREACHED:&lt;why&gt;.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Registry = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // ---- reached LIVE (OneRowPerKeyLiveTests) ----
        ["Kor.Operations.Business/ArFinancialsService.cs::LoadInvoiceArBalances"] = "LIVE:Invoice and Wbs1 - invoice rows per (WBS1, invoice, age bucket), project rows per WBS1 = AR lines; OFFLINE ArInvoicePhaseGroupingTests.Grouping_PreservesTotalAndCollectionsSubset_AndUsesBothKeys (phase rows of one invoice)",
        ["Kor.Operations.Business/ArFinancialsService.cs::LoadFirmwideArTotals"] = "LIVE:Invoice - the firmwide AR the invoice rows must sum to",
        ["Kor.Operations.Mcp/Collections/CollectionsRepository.cs::GetOpenArByClientAsync"] = "LIVE:Invoice - the Deltek half (BuildOpenArSql's OPENQUERY text) per invoice, original = LedgerAR IN lines (D47); the Mcp OUTER APPLY half (D49) only as text, CollectionsSqlShapeTests",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadBaseProjectsSync"] = "LIVE:Wbs1 - snapshot rows per WBS1; OFFLINE FinancialsScopeAuditFixesTests.D101_TwoMasterRowsForOneProject_CountOnce (KeepOneRowPerProject)",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadClientPortfolioSync"] = "LIVE:Client - one row per client, AR = the client's own invoices (D11); OFFLINE OneRowPerKeyQueryRegistryTests.D11_RollUpClients_*",
        ["Kor.Operations.Business/UtilizationService.cs::LoadUtilization30ProjectRows"] = "LIVE:Wbs1 - project rows unique (hours not reference-checked)",
        ["Kor.Operations.Business/BacklogService.cs::LoadActiveProjectsFirmwide"] = "LIVE:Wbs1 - backlog top projects unique (amounts not reference-checked)",
        ["Kor.Operations.Business/Analytics/ProjectAnalyticsService.cs::LoadProjectRowsSync"] = "LIVE:Wbs1 - Historical project rows unique",
        ["Kor.Operations.Business/Analytics/EmployeeAnalyticsService.cs::LoadEmployeeRatesSync"] = "LIVE:Employee - one rate row per ID (D19)",
        ["Kor.Operations.Business/Analytics/EmployeeAnalyticsService.cs::LoadEmployeeProjectHoursSync"] = "LIVE:Employee - one row per (ID, job), hours = tkDetail lines (D30)",
        ["Kor.Operations.Business/GlProfitLossService.cs::LoadSections"] = "LIVE:Account - P&L detail one row per (section, line group)",
        ["Kor.Operations.Business/GlProfitLossService.cs::LoadLineGroups"] = "LIVE:Account - P&L detail one row per (section, line group)",
        ["Kor.Operations.Business/GlProfitLossService.cs::LoadAmountsByGroupAndPeriod"] = "LIVE:Account - dictionary per (group, period); its sums to the accounts are fin-c1's (D81)",
        ["Kor.Operations.Business/GlProfitLossService.cs::LoadOffStatement"] = "LIVE:Account - one line per account number on no statement line; amounts proved by DeltekProofLiveTests.S3 (P3)",

        // ---- per-key results NOT reached by C4 (the key cannot repeat in a dictionary; an amount doubled inside the
        //      SQL GROUP BY is not reference-checked here) ----
        ["Kor.Operations.App/Financials/JobActivity.cs::Load"] = "NOTREACHED: Dictionary per WBS1 (first and last invoice, last time entry) and one headcount; the figures built on them (idle backlog, cold clients, tenure start, team-days) are proved by DeltekProofLiveTests.S1_Overview, S4_Clients and S5_Forecast",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadFeeBilledSync"] = "NOTREACHED: Dictionary per WBS1 (LedgerAR invoices, BillingSql); amounts proved by DeltekProofLiveTests.S1_Overview",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadHourlyRevenueSync"] = "NOTREACHED: Dictionary per WBS1 (PRSummaryMain x PR phases); amount not reference-checked",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadFeeSplitSync"] = "NOTREACHED: Dictionary per WBS1; amount not reference-checked",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadHoursByLaborSync"] = "NOTREACHED: Dictionary per (WBS1, labor code); hours not reference-checked",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadCostByLaborSync"] = "NOTREACHED: Dictionary per (WBS1, labor code); cost not reference-checked",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadEarlierLaborSync"] = "NOTREACHED: Dictionary per WBS1 (labour posted before 2019, JobCostSql); amounts proved by DeltekProofLiveTests.S1_Overview",
        ["Kor.Operations.App/Financials/ExecutiveSummaryDeltekLoader.cs::LoadDoubtfulAllowance"] = "NOTREACHED: one total (GL account 1205); amount proved by DeltekProofLiveTests.S2",
        ["Kor.Operations.Business/GlProfitLossService.cs::LoadOwnDividend"] = "NOTREACHED: one line (account 4500 per period); amounts proved by DeltekProofLiveTests.S3",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadApSync"] = "NOTREACHED: Dictionary per WBS1 (supplier costs, JobCostSql); amounts proved by DeltekProofLiveTests.S1_Overview",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadClientLookupSync"] = "NOTREACHED: Dictionary per WBS1 -> client (latest AR client)",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadInCollectionsByWbs1AndClientSync"] = "NOTREACHED: Dictionary per (WBS1, client) over the Mcp case list (Mcp DB not reachable from this PC)",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadInspectionCountsSync"] = "NOTREACHED: Dictionary per WBS1 (inspection days)",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadInspectionAllowancesSync"] = "NOTREACHED: Dictionary per WBS1 (custom-field allowance)",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadPeerProjectsSync"] = "NOTREACHED: peer project list for budgets (per WBS1, not checked)",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadDeadlinesSync"] = "NOTREACHED: deadlines per WBS1 (not checked)",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadJobNamesSync"] = "NOTREACHED: Dictionary per WBS1 (name, PM, drafting manager; the first master row wins)",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadUsaBilledByYearSync"] = "NOTREACHED: summed per year over the periods and the chunks read (a year comes back once per period and chunk and is added up, FxYearSplit.Build)",
        ["Kor.Operations.App/Financials/FinancialsService.cs::GetRecentDraftersAsync"] = "NOTREACHED: Dictionary per WBS1 -> drafter names",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadRevenueHistorySync"] = "NOTREACHED: per month (firm revenue history)",
        ["Kor.Operations.App/Financials/Loaders/RevenueLoader.cs::LoadPayerByWbs1"] = "NOTREACHED: Dictionary per WBS1 -> payer",
        ["Kor.Operations.App/Financials/Loaders/RevenueLoader.cs::LoadPrAmountByProjectForPeriods"] = "NOTREACHED: rows per (WBS1, period) for the revenue trend",
        ["Kor.Operations.App/Financials/Loaders/RevenueLoader.cs::LoadPrSummaryByPeriod"] = "NOTREACHED: Dictionary per period",
        ["Kor.Operations.App/Financials/Loaders/RevenueLoader.cs::TryLoadCalendar"] = "NOTREACHED: Dictionary per accounting period (calendar)",
        ["Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml.cs::EmployeeEntry_DrillDown"] = "NOTREACHED: window code-behind (one employee's time lines on one job)",
        ["Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml.cs::HourlyExtra_DrillDown"] = "NOTREACHED: window code-behind (hourly-extra lines on one job)",
        ["Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml.cs::LoadFeeElementsAsync"] = "NOTREACHED: window code-behind (fee elements per phase of one job)",
        ["Kor.Operations.App/Financials/ProjectFinancialDetailWindow.xaml.cs::TeamBreakdownExpander_Expanded"] = "NOTREACHED: window code-behind, team per employee ID on one job (D88: a grouping-KEY fault, which no-key-twice cannot see)",
        ["Kor.Operations.App/PMTools/CalendarHeatmapPanel.xaml.cs::ReadDays"] = "NOTREACHED: panel code-behind (per day, per job)",
        ["Kor.Operations.App/PMTools/ProjectWeekDrillDownWindow.xaml.cs::LoadWeekRowsForProject"] = "NOTREACHED: window code-behind (per week)",
        ["Kor.Operations.App/PMTools/StaffHoursDetailWindow.xaml.cs::LoadProjectRows"] = "NOTREACHED: window code-behind (per job for one person)",
        ["Kor.Operations.App/PMTools/StaffHoursDetailWindow.xaml.cs::LoadWeekRows"] = "NOTREACHED: window code-behind (per week for one person)",
        ["Kor.Operations.App/PMTools/StaffUtilizationWindow.xaml.cs::ReadRows"] = "NOTREACHED: window code-behind, per employee (D40 EMCompany read once per person; 0 employees with two EMCompany rows today)",
        ["Kor.Operations.App/PMTools/Inspections/InspectionsDataService.cs::LoadBookings"] = "NOTREACHED: inspection bookings (KorInspections DB)",
        ["Kor.Operations.App/PMTools/Inspections/InspectionsDataService.cs::LoadDeltek"] = "NOTREACHED: inspection days per job (Deltek)",
        ["Kor.Operations.Business/Analytics/EmployeeAnalyticsService.cs::LoadEmployeeIds"] = "NOTREACHED: Deltek IDs for the identity links (per ID)",
        ["Kor.Operations.Business/Analytics/EmployeeAnalyticsService.cs::LoadEmployeeWeeklyUtilizationSync"] = "NOTREACHED: per (employee, week)",
        ["Kor.Operations.Business/Analytics/EmployeeAnalyticsService.cs::LoadQuarterlyEmployeeHoursSync"] = "NOTREACHED: per (employee, quarter)",
        ["Kor.Operations.Business/Analytics/ProjectAnalyticsService.cs::LoadRevenueTimelineSync"] = "NOTREACHED: Dictionary per WBS1 -> periods",
        ["Kor.Operations.Business/BacklogService.cs::LoadFeeBilledFirmwide"] = "NOTREACHED: Dictionary per WBS1 (LedgerAR invoices, BillingSql); amount not reference-checked",
        ["Kor.Operations.Business/BacklogService.cs::LoadHourlyRevenueFirmwide"] = "NOTREACHED: Dictionary per WBS1; amount not reference-checked",
        ["Kor.Operations.Business/BilledFinancialsService.cs::LoadAccountNames"] = "NOTREACHED: Dictionary per account -> name",
        ["Kor.Operations.Business/BilledFinancialsService.cs::LoadLedgerRanges"] = "NOTREACHED: ledger amounts per (period, account range)",
        ["Kor.Operations.Business/BilledFinancialsService.cs::LoadLedgerTransactionsAsync"] = "NOTREACHED: transaction drill (lines, no key)",
        ["Kor.Operations.Business/BilledFinancialsService.cs::LoadPartnerBilledRevenueByPeriod"] = "NOTREACHED: per (partner, period)",
        ["Kor.Operations.Business/BilledFinancialsService.cs::LoadReconciliation"] = "NOTREACHED: billed vs posted per period",
        ["Kor.Operations.Business/BilledFinancialsService.cs::LoadRevenue"] = "NOTREACHED: revenue per (period, account)",
        ["Kor.Operations.Business/CashFinancialsService.cs::LoadBankAccounts"] = "NOTREACHED: per bank account",
        ["Kor.Operations.Business/CashFinancialsService.cs::LoadCashHistory"] = "NOTREACHED: per (period) and per account",
        ["Kor.Operations.Business/CashFinancialsService.cs::LoadUnpostedCashOverlay"] = "NOTREACHED: Dictionary per (account, org)",
        ["Kor.Operations.Business/CashFinancialsService.cs::LoadPostedCash"] = "NOTREACHED: Dictionary per (account, org)",
        ["Kor.Operations.Business/CashFinancialsService.cs::LoadPostedAhead"] = "NOTREACHED: ledger lines per (account, org, period, posting run) and the GL summary per (account, org, period)",
        ["Kor.Operations.Business/RecentBilledService.cs::LoadPerPeriodFirmwide"] = "NOTREACHED: Dictionary per (period, currency)",
        ["Kor.Operations.Business/ImpactHistory.cs::LoadAsync"] = "NOTREACHED: impact ledger rows per (period, project)",
        ["Kor.Operations.Mcp/Alerts/Rules/Cash/ArAgingRule.cs::RunAsync"] = "NOTREACHED: Mcp DB (D106 case-link exclusion, text only in CollectionsSqlShapeTests)",
        ["Kor.Operations.Mcp/Alerts/Rules/Legal/LegalRuleBase.cs::RunAsync"] = "NOTREACHED: Mcp DB (legal alert rules)",
        ["Kor.Operations.Mcp/Collections/CollectionsRepository.cs::GetActiveCaseInvoicesAsync"] = "NOTREACHED: Mcp DB, case links per (WBS1, invoice)",
        ["Kor.Operations.Mcp/Collections/CollectionsRepository.cs::GetByIdAsync"] = "NOTREACHED: Mcp DB, one case and its invoices",
        ["Kor.Operations.Mcp/Collections/CollectionsRepository.cs::QueryCasesAsync"] = "NOTREACHED: Mcp DB, cases with a COUNT subquery per case",

        // ---- no key: a scalar, a schema probe, or a write ----
        ["Kor.Operations.App/Financials/DeltekSchemaValidator.cs::HasColumn"] = "NOKEY: schema probe",
        ["Kor.Operations.App/Financials/DeltekSchemaValidator.cs::RunValidationAsync"] = "NOKEY: schema probe",
        ["Kor.Operations.App/Financials/FinancialsService.cs::LoadMaxPostedPeriodSync"] = "NOKEY: one period",
        ["Kor.Operations.App/Financials/Loaders/GlPnlT12moLoader.cs::LoadMaxGlPeriod"] = "NOKEY: one period",
        ["Kor.Operations.App/Financials/Loaders/RevenueLoader.cs::LoadLedgerArInvoicedSince"] = "NOKEY: one firm-wide amount (not reference-checked)",
        ["Kor.Operations.Business/Analytics/EmployeeIdentityLinkStore.cs::LoadAsync"] = "NOKEY: app DB link list (Ian's approved links)",
        ["Kor.Operations.Business/FxRateStore.cs::LoadAsync"] = "NOKEY: app DB rate tables, read whole (a date and a year are their keys, migration 017)",
        ["Kor.Operations.Business/FxRateStore.cs::Load"] = "NOKEY: app DB rate tables, read whole (a date and a year are their keys, migration 017)",
        ["Kor.Operations.App/PMTools/EmployeeScoreSnapshotStore.cs::LoadTrendAsync"] = "NOKEY: app DB snapshots for one employee",
        ["Kor.Operations.App/PMTools/EmployeeScoreSnapshotStore.cs::SaveSnapshotsAsync"] = "NOKEY: write (app DB)",
        ["Kor.Operations.Business/Analytics/FirmAnalyticsService.cs::LoadFirmUtilizationSync"] = "NOKEY: firm-wide stats (not reference-checked)",
        ["Kor.Operations.Business/BilledFinancialsService.cs::LoadMaxBilledPeriod"] = "NOKEY: one period",
        ["Kor.Operations.Business/BilledFinancialsService.cs::LoadMaxPostedPeriod"] = "NOKEY: one period",
        ["Kor.Operations.Business/CashFinancialsService.cs::FindLatestGlPeriodForAccounts"] = "NOKEY: one period",
        ["Kor.Operations.Business/FirmHealthService.cs::LoadTrailing12MoBilled"] = "NOKEY: one firm-wide amount (D57; not reference-checked)",
        ["Kor.Operations.Business/FirmHealthService.cs::LoadTrailing12MoDirectLaborCost"] = "NOKEY: one firm-wide amount (D57 EMCompany join removed; not reference-checked)",
        ["Kor.Operations.Business/GlProfitLossService.cs::LoadTables"] = "NOKEY: GL table list",
        ["Kor.Operations.Business/GlProfitLossService.cs::HasAnyGlSummaryInRange"] = "NOKEY: existence probe",
        ["Kor.Operations.Business/GlProfitLossService.cs::LoadLineItemTransactionsAsync"] = "NOKEY: transaction drill (lines); sums to the line are fin-c1's",
        ["Kor.Operations.Business/GlProfitLossService.cs::LoadMaxGlPeriodSync"] = "NOKEY: one period",
        ["Kor.Operations.Business/RecentBilledService.cs::LoadLatestPeriods"] = "NOKEY: period list",
        ["Kor.Operations.Business/UtilizationService.cs::LoadUtilization30Firmwide"] = "NOKEY: one firm-wide aggregate (D58 EMCompany as EXISTS; not reference-checked)",
        ["Kor.Operations.Mcp/Alerts/AlertRepository.cs::AcknowledgeAsync"] = "NOKEY: write (alert store)",
        ["Kor.Operations.Mcp/Alerts/AlertRepository.cs::HasRecentAsync"] = "NOKEY: existence probe (alert store)",
        ["Kor.Operations.Mcp/Alerts/AlertRepository.cs::InsertAsync"] = "NOKEY: write (alert store)",
        ["Kor.Operations.Mcp/Alerts/AlertRepository.cs::QueryAlertsAsync"] = "NOKEY: alert store list (one row per alert by its id)",
        ["Kor.Operations.Mcp/Collections/CollectionsRepository.cs::InsertAsync"] = "NOKEY: write (Mcp DB)",
        ["Kor.Operations.Mcp/Collections/CollectionsRepository.cs::ReplaceInvoicesInternalAsync"] = "NOKEY: write (Mcp DB)",
        ["Kor.Operations.Mcp/Collections/CollectionsRepository.cs::UpdateAsync"] = "NOKEY: write (Mcp DB)",
    };

    /// <summary>
    /// OFFLINE half for the client key (D11), through the production roll-up (FinancialsService.RollUpClients) over
    /// synthetic rows a live Deltek does not hold today: one job read TWICE (a repeated master row, D101) whose invoices are
    /// billed to two clients, one invoice on two AR phase rows. Asserts one row per client, the job's fee once, and each
    /// client carrying only its own invoices. Reached by reflection so the file compiles on code without the method (the
    /// code Codex audited rolled up inside the loader; there this test fails with "not on this code", which is NOT the red
    /// - the red is the live per-client test).
    /// </summary>
    [Fact]
    public void D11_RollUpClients_OneRowPerClient_FeeOnce_ArFollowsTheInvoiceClient()
    {
        var rollUp = typeof(Kor.Operations.Financials.FinancialsService).GetMethod("RollUpClients",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        Assert.True(rollUp is not null, "FinancialsService.RollUpClients is not on this code (NOT REACHED offline)");

        static Kor.Operations.Financials.ClientProjectRow Job() => new() { Wbs1 = "P1", Name = "Job", Fee = 1_000, Status = "A" };
        var projects = new List<(Kor.Operations.Financials.ClientProjectRow, string, string, double)>
        {
            (Job(), "A", "Client A", 1.0),
            (Job(), "A", "Client A", 1.0), // the same master row read twice
        };
        static Kor.Operations.Financials.ArInvoiceOutstandingRow Inv(string invoice, string client, double balance)
            => new("P1", "", "", invoice, client, "Client " + client, null, null, 10, balance);
        var invoices = new List<Kor.Operations.Financials.ArInvoiceOutstandingRow>
        {
            Inv("INV1", "A", 450), Inv("INV1", "A", 450), // one invoice on two AR phase rows
            Inv("INV2", "B", 100),
        };

        var rolls = (List<Kor.Operations.Financials.ClientRollupRow>)rollUp!.Invoke(null, new object?[] { projects, invoices, null, new DateTime(2026, 12, 21) })!;

        Assert.Equal(new[] { "A", "B" }, rolls.Select(r => r.ClientId).OrderBy(c => c, StringComparer.Ordinal).ToArray());
        var a = rolls.Single(r => r.ClientId == "A");
        var b = rolls.Single(r => r.ClientId == "B");
        Assert.Equal(1, a.ProjectCount);
        Assert.Equal(1_000, a.LifetimeFee, precision: 6);
        Assert.Equal(900, a.Outstanding, precision: 6);
        Assert.Equal(100, b.Outstanding, precision: 6);
        Assert.Equal(0, b.LifetimeFee, precision: 6);
    }

    [Fact]
    public void EverySqlRunningMethod_IsFiledWithTheKeyItClaims()
    {
        var found = ScanSqlMethods();
        var missing = found.Where(f => !Registry.ContainsKey(f)).OrderBy(f => f, StringComparer.Ordinal).ToList();
        var gone = Registry.Keys.Where(k => !found.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0 && gone.Count == 0,
            $"{found.Count} SQL-running methods found in {string.Join(", ", ScannedFolders)}.\n" +
            $"NOT FILED ({missing.Count}): file each with the key it claims and how C4 reaches it:\n  " + string.Join("\n  ", missing) +
            $"\nFILED BUT NOT FOUND ({gone.Count}):\n  " + string.Join("\n  ", gone));
    }

    /// <summary>
    /// Class check K14 (third Codex review, 23 Dec 2026): A SAVED FIGURE SAYS WHICH RULE AND WHICH LOAD MADE IT. Every table the scanned
    /// folders write to is filed here: a computed figure with its rule column, its time column and the reader that filters on the rule;
    /// anything else with why it is not one. A new written table fails until it is filed.
    /// COMPARES: the tables named after INSERT INTO, MERGE and UPDATE in the scanned folders, and for a computed figure that the save
    /// writes both columns and the reader tests the rule. DOES NOT COMPARE: whether the version written is the right one, nor tables
    /// written through a helper in another folder (the financial snapshots, package 3's rows D66a and D01). A same-class fault it would
    /// NOT catch: an older build on a PC that updates a versioned row and leaves its number as it was (018's KNOWN LIMIT).
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> WrittenTables = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["dbo.EmployeeScoreSnapshots"] = "COMPUTED",
        ["Mcp.Alert"] = "an alert raised, with its own rule name and time",
        ["Mcp.CollectionsCase"] = "a case a person opens",
        ["Mcp.CollectionsCaseInvoice"] = "a case's invoice links",
    };

    [Fact]
    public void K14_EverySavedFigure_SaysItsRuleAndItsLoad()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        var tables = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in ScannedFolders)
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar)), "*.cs", SearchOption.AllDirectories))
                foreach (Match m in Regex.Matches(File.ReadAllText(file), @"(?:INSERT INTO|MERGE|UPDATE)\s+((?:dbo|Mcp)\.\w+)"))
                    tables.Add(m.Groups[1].Value);
        Assert.Equal(WrittenTables.Keys.OrderBy(k => k, StringComparer.Ordinal), tables.OrderBy(k => k, StringComparer.Ordinal));

        var save = Kor.Operations.PMTools.EmployeeScoreSnapshotStore.SaveSql(versioned: true);
        Assert.Contains("RuleVersion = s.RuleVersion", save, StringComparison.Ordinal);               // the update
        Assert.Equal(2, Regex.Matches(save, @", s\.RuleVersion\)|, RuleVersion\)\s+VALUES").Count);    // the insert, both halves
        // The load's time: the date saved is the quarter of the read. ThirdReviewPackage6Tests.D35_QuarterComesFromTheLoad_NotTheClock runs it; here, the source.
        Assert.Contains("var quarterStart = QuarterStartOf(LoadedAt);", File.ReadAllText(Path.Combine(root, "Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs")), StringComparison.Ordinal);
        var other = new Kor.Operations.PMTools.EmployeeScoreSnapshot { SnapshotDate = new DateTime(2026, 7, 1), RuleVersion = Kor.Operations.PMTools.EmployeePerformanceService.GradeRuleVersion + 1 };
        var none = new Kor.Operations.PMTools.EmployeeScoreSnapshot { SnapshotDate = new DateTime(2026, 7, 1) };
        Assert.Empty(Kor.Operations.PMTools.EmployeeScoreSnapshotStore.ChooseTrend(new[] { ("A", other), ("A", none) }, "A"));
    }

    [Fact]
    public void EveryRegistryEntry_NamesACoverageKind()
    {
        var bad = Registry.Where(kv => !Regex.IsMatch(kv.Value, @"^(LIVE:(Invoice|Wbs1|Client|Employee|Account)|OFFLINE:\S+|NOKEY:.+|NOTREACHED:.+)"))
            .Select(kv => kv.Key + " => " + kv.Value).ToList();
        Assert.True(bad.Count == 0, "Registry entries with no coverage kind:\n  " + string.Join("\n  ", bad));
    }

    /// <summary>
    /// NEW INSTANCES (latent, row 10464): joins to a project MASTER row (dbo.PR / dbo.ProjectCustomTabFields) that hold
    /// WBS2 blank but not WBS3 - the D101 mechanism. C4 found 18 (D101 fixed LoadBaseProjectsSync only); D18 fixed one and
    /// fin-r2d the other 17 on 21 Dec, so the list is EMPTY and any new such join fails here. A job with a second blank-WBS2
    /// row would repeat every line joined to it. Deltek holds none today (OneRowPerKeyLiveTests.PerWbs1 prints that), so
    /// they cannot fail live; this list holds them visible. Counted per file: a new such join, or one fixed, fails until
    /// the list is changed. Text check only (it reads the ON clause up to the next JOIN / WHERE / GROUP BY / quote).
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, int> KnownMasterJoinsWithoutWbs3 = new Dictionary<string, int>(StringComparer.Ordinal)
    {
    };

    [Fact]
    public void MasterRowJoinsWithoutWbs3_AreTheKnownLatentInstances()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        var join = new Regex(@"JOIN\s+\S*dbo\.(?:PR|ProjectCustomTabFields)\s+\w+\s+ON\b", RegexOptions.CultureInvariant);
        var end = new Regex(@"\b(?:JOIN|WHERE|GROUP\s+BY|ORDER\s+BY)\b|""", RegexOptions.CultureInvariant);
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        var total = 0;
        foreach (var folder in ScannedFolders)
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar)), "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal)) continue;
                var text = File.ReadAllText(file);
                foreach (Match m in join.Matches(text))
                {
                    total++;
                    var rest = text.Substring(m.Index + m.Length);
                    var stop = end.Match(rest);
                    var on = stop.Success ? rest.Substring(0, stop.Index) : rest;
                    if (!on.Contains("WBS3", StringComparison.Ordinal)) found[rel] = (found.TryGetValue(rel, out var n) ? n : 0) + 1;
                }
            }
        var diff = found.Keys.Union(KnownMasterJoinsWithoutWbs3.Keys)
            .Select(f => (File: f, Now: found.TryGetValue(f, out var a) ? a : 0, Known: KnownMasterJoinsWithoutWbs3.TryGetValue(f, out var k) ? k : 0))
            .Where(x => x.Now != x.Known).Select(x => $"{x.File}: {x.Now} now, {x.Known} known").ToList();
        Assert.True(diff.Count == 0,
            $"{found.Values.Sum()} of {total} PR / ProjectCustomTabFields joins hold WBS2 blank but not WBS3 (D101 mechanism); the known list differs:\n  " + string.Join("\n  ", diff));
    }

    internal static HashSet<string> ScanSqlMethods()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in ScannedFolders)
        {
            var dir = Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(Directory.Exists(dir), $"Scanned folder {folder} does not exist under {root}.");
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal)) continue;
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal) || !SqlSite.IsMatch(lines[i])) continue;
                    var method = "(no method above)";
                    for (var j = i; j >= 0; j--)
                    {
                        var m = MethodDecl.Match(lines[j]);
                        if (m.Success) { method = m.Groups["name"].Value; break; }
                        // A declaration split over two lines: "private (double A, double B)" then "    Name(args".
                        var split = SplitDeclName.Match(lines[j]);
                        if (split.Success && j > 0 && SplitDeclHead.IsMatch(lines[j - 1])) { method = split.Groups["name"].Value; break; }
                    }
                    found.Add($"{rel}::{method}");
                }
            }
        }
        return found;
    }
}

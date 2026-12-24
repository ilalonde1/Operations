#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Kor.Operations.Core;

namespace Kor.Operations.Financials;

public enum MetricKind
{
    Kpi,
    Trend,
    Alert
}

public sealed class MetricDetailVm : ObservableObject
{
    private const int ProjectPageSize = 12;
    private const int ArPageSize = 12;
    private const int ArInvoicePageSize = 12;
    private const int BacklogPageSize = 12;
    private const int BillingsPageSize = 12;
    private const int BudgetBurnPageSize = 12;
    private const int UtilizationPageSize = 12;
    private const int DeliveryRiskPageSize = 12;
    private const int TrendPayerPageSize = 12;
    private readonly PaginatedGrid<KpiProjectDrilldownRow, ProjectDrilldownRowVm> _projectGrid;
    private readonly UnpagedGrid<KpiCashHistoryRow, CashHistoryRowVm> _cashHistoryGrid;
    private readonly UnpagedGrid<KpiCashAccountRow, CashAccountRowVm> _cashAccountsGrid;
    private readonly PaginatedGrid<KpiArOutstandingRow, ArOutstandingRowVm> _arOutstandingGrid;
    private readonly PaginatedGrid<KpiArInvoiceRow, ArInvoiceRowVm> _arInvoiceGrid;
    private readonly PaginatedGrid<KpiBacklogRow, BacklogRowVm> _backlogGrid;
    private readonly PaginatedGrid<KpiBillingsRow, BillingsRowVm> _billingsGrid;
    private readonly PaginatedGrid<KpiBudgetBurnRow, BudgetBurnRowVm> _budgetBurnGrid;
    private readonly PaginatedGrid<KpiUtilizationRow, UtilizationRowVm> _utilizationGrid;
    private readonly PaginatedGrid<KpiDeliveryRiskRow, DeliveryRiskRowVm> _deliveryRiskGrid;
    private readonly PaginatedGrid<TrendPayerRow, TrendPayerRowVm> _trendPayerGrid;

    public MetricKind Kind { get; }
    public string KindLabel { get; }
    public string Title { get; }
    public string ValueText { get; }
    public Visibility ValueVisibility { get; }
    public string Definition { get; }
    public Visibility DefinitionVisibility => string.IsNullOrWhiteSpace(Definition) ? Visibility.Collapsed : Visibility.Visible;
    public IReadOnlyList<string> BulletPoints { get; }
    public Visibility BulletPointsVisibility => BulletPoints.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public IReadOnlyList<FactRow> Facts { get; }
    public Visibility FactsVisibility => Facts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string SubText { get; }
    public string StatusMessage { get; }
    public Visibility StatusVisibility { get; }

    public Visibility TrendVisibility { get; }
    public PointCollection TrendPoints { get; } = new();
    public string TrendHint { get; }
    public string TrendStats { get; }


    public string TechnicalQueryText { get; }
    public Visibility TechnicalQueryVisibility { get; }

    public ObservableCollection<ProjectDrilldownRowVm> PagedProjectDrilldownRows => _projectGrid.PagedRows;
    public Visibility ProjectDrilldownVisibility => _projectGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string ProjectDrilldownCountText => $"{_projectGrid.RowCount:N0} projects";
    public bool CanGoToPreviousProjectPage => _projectGrid.CanGoPrev;
    public bool CanGoToNextProjectPage => _projectGrid.CanGoNext;
    public string ProjectPageText => _projectGrid.PageText;
    public ObservableCollection<CashHistoryRowVm> PagedCashHistoryRows => _cashHistoryGrid.PagedRows;
    public Visibility CashHistoryVisibility => _cashHistoryGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string CashHistoryCountText => $"{_cashHistoryGrid.RowCount:N0} periods";
    public ObservableCollection<CashAccountRowVm> PagedCashAccountRows => _cashAccountsGrid.PagedRows;
    public Visibility CashAccountsVisibility => _cashAccountsGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string CashAccountsCountText => $"{_cashAccountsGrid.RowCount:N0} accounts";
    public ObservableCollection<ArOutstandingRowVm> PagedArOutstandingRows => _arOutstandingGrid.PagedRows;
    public Visibility ArOutstandingVisibility => _arOutstandingGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string ArOutstandingCountText => $"{_arOutstandingGrid.RowCount:N0} projects";
    public bool CanGoToPreviousArPage => _arOutstandingGrid.CanGoPrev;
    public bool CanGoToNextArPage => _arOutstandingGrid.CanGoNext;
    public string ArPageText => _arOutstandingGrid.PageText;
    public string ArAgingSummaryText
    {
        get
        {
            if (_arOutstandingGrid.RowCount == 0) return string.Empty;
            var total = _arOutstandingGrid.AllRows.Sum(r => r.Total);
            if (Math.Abs(total) < 0.005) return string.Empty;
            var current = _arOutstandingGrid.AllRows.Sum(r => r.Current);
            var aged31 = _arOutstandingGrid.AllRows.Sum(r => r.Aged31To60);
            var aged61 = _arOutstandingGrid.AllRows.Sum(r => r.Aged61To90);
            var aged90 = _arOutstandingGrid.AllRows.Sum(r => r.Aged90Plus);
            var undated = _arOutstandingGrid.AllRows.Sum(r => r.Undated);
            var over60 = aged61 + aged90;
            var pctOver60 = over60 / total;
            return string.Format(
                CultureInfo.CurrentCulture,
                "Current {0:C0} | 31-60 {1:C0} | 61-90 {2:C0} | 90+ {3:C0} | Over 60 {4}",
                current, aged31, aged61, aged90, PercentText.Of(pctOver60, "P1"))
                // Open balance on lines with no date is in the total and in no bucket; without this the buckets fall short of it.
                + (Math.Abs(undated) < 0.005 ? "" : string.Format(CultureInfo.CurrentCulture, " | No date {0:C0}", undated));
        }
    }
    public ObservableCollection<ArInvoiceRowVm> PagedArInvoiceRows => _arInvoiceGrid.PagedRows;
    public Visibility ArInvoiceVisibility => _arInvoiceGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string ArInvoiceCountText => $"{_arInvoiceGrid.RowCount:N0} invoice rows";
    public bool CanGoToPreviousArInvoicePage => _arInvoiceGrid.CanGoPrev;
    public bool CanGoToNextArInvoicePage => _arInvoiceGrid.CanGoNext;
    public string ArInvoicePageText => _arInvoiceGrid.PageText;
    public ObservableCollection<BacklogRowVm> PagedBacklogRows => _backlogGrid.PagedRows;
    public Visibility BacklogVisibility => _backlogGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string BacklogCountText => $"{_backlogGrid.RowCount:N0} projects";
    public bool CanGoToPreviousBacklogPage => _backlogGrid.CanGoPrev;
    public bool CanGoToNextBacklogPage => _backlogGrid.CanGoNext;
    public string BacklogPageText => _backlogGrid.PageText;
    public string BacklogSummaryText
    {
        get
        {
            if (_backlogGrid.RowCount == 0) return string.Empty;
            var totalBacklog = _backlogGrid.AllRows.Sum(r => r.Backlog);
            var top5 = _backlogGrid.AllRows.OrderByDescending(r => r.Backlog).Take(5).Sum(r => r.Backlog);
            var top5Pct = totalBacklog <= 0.0 ? 0.0 : top5 / totalBacklog;
            return string.Format(
                CultureInfo.CurrentCulture,
                "Total backlog {0:C0} | Top 5 concentration {1}",
                totalBacklog, PercentText.Share(top5Pct, Math.Max(0.0, totalBacklog), "P1"));
        }
    }
    public ObservableCollection<BillingsRowVm> PagedBillingsRows => _billingsGrid.PagedRows;
    public Visibility BillingsVisibility => _billingsGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string BillingsCountText => $"{_billingsGrid.RowCount:N0} projects";
    public bool CanGoToPreviousBillingsPage => _billingsGrid.CanGoPrev;
    public bool CanGoToNextBillingsPage => _billingsGrid.CanGoNext;
    public string BillingsPageText => _billingsGrid.PageText;
    public string BillingsSummaryText
    {
        get
        {
            if (_billingsGrid.RowCount == 0) return string.Empty;
            var total = _billingsGrid.AllRows.Sum(r => r.FeeBilledWithUnposted); // E9: as the tile and the rows
            var top5 = _billingsGrid.AllRows.OrderByDescending(r => r.FeeBilledWithUnposted).Take(5).Sum(r => r.FeeBilledWithUnposted);
            var top5Pct = total <= 0.0 ? 0.0 : top5 / total;
            return string.Format(
                CultureInfo.CurrentCulture,
                "Total billed {0:C0} | Top 5 concentration {1}",
                total, PercentText.Share(top5Pct, Math.Max(0.0, total), "P1"));
        }
    }
    public ObservableCollection<BudgetBurnRowVm> PagedBudgetBurnRows => _budgetBurnGrid.PagedRows;
    public Visibility BudgetBurnVisibility => _budgetBurnGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string BudgetBurnCountText => $"{_budgetBurnGrid.RowCount:N0} projects";
    public bool CanGoToPreviousBudgetBurnPage => _budgetBurnGrid.CanGoPrev;
    public bool CanGoToNextBudgetBurnPage => _budgetBurnGrid.CanGoNext;
    public string BudgetBurnPageText => _budgetBurnGrid.PageText;
    public string BudgetBurnSummaryText
    {
        get
        {
            if (_budgetBurnGrid.RowCount == 0) return string.Empty;
            // Second look, 9b: with no budget among the listed jobs the burn is a share of nothing: a dash, as on the rows (it read 0.0%).
            var weightedBurn = _budgetBurnGrid.AllRows.Sum(r => r.EngBudget) <= 0.0
                ? PercentText.None
                : PercentText.Of(_budgetBurnGrid.AllRows.Sum(r => r.EngHours) / _budgetBurnGrid.AllRows.Sum(r => r.EngBudget), "P1");
            var overBudgetCount = _budgetBurnGrid.AllRows.Count(r => r.RemainingHours < 0.0);
            return string.Format(
                CultureInfo.CurrentCulture,
                "Burn of listed projects {0} | Over budget projects {1:N0}",
                weightedBurn, overBudgetCount);
        }
    }
    public ObservableCollection<UtilizationRowVm> PagedUtilizationRows => _utilizationGrid.PagedRows;
    public Visibility UtilizationVisibility => _utilizationGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string UtilizationCountText => $"{_utilizationGrid.RowCount:N0} projects";
    public bool CanGoToPreviousUtilizationPage => _utilizationGrid.CanGoPrev;
    public bool CanGoToNextUtilizationPage => _utilizationGrid.CanGoNext;
    public string UtilizationPageText => _utilizationGrid.PageText;
    public string UtilizationSummaryText
    {
        get
        {
            if (_utilizationGrid.RowCount == 0) return string.Empty;
            var billable = _utilizationGrid.AllRows.Sum(r => r.BillableHours);
            var nonBillable = _utilizationGrid.AllRows.Sum(r => r.NonBillableHours);
            var total = _utilizationGrid.AllRows.Sum(r => r.TotalHours);
            var pct = total <= 0.0 ? PercentText.None : PercentText.Of(billable / total, "P1");   // second look, 9b: no hours, no share: a dash
            return string.Format(
                CultureInfo.CurrentCulture,
                "Billable {0:N1} hrs | Non-billable {1:N1} hrs | Firmwide utilization {2}",
                billable, nonBillable, pct);
        }
    }
    public ObservableCollection<DeliveryRiskRowVm> PagedDeliveryRiskRows => _deliveryRiskGrid.PagedRows;
    public Visibility DeliveryRiskVisibility => _deliveryRiskGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string DeliveryRiskCountText => $"{_deliveryRiskGrid.RowCount:N0} projects";
    public bool CanGoToPreviousDeliveryRiskPage => _deliveryRiskGrid.CanGoPrev;
    public bool CanGoToNextDeliveryRiskPage => _deliveryRiskGrid.CanGoNext;
    public string DeliveryRiskPageText => _deliveryRiskGrid.PageText;
    /// <summary>The name of the drill's third count (row 10574, 22 Dec 2026). It read "Over budget 80" beside the Projects Over
    /// Budget tile's 87: this one counts only the Critical and At Risk jobs listed here that are over on engineering hours.</summary>
    internal const string DeliveryRiskOverLabel = "Of these, " + OverBudgetNames.Engineering;

    public string DeliveryRiskSummaryText
    {
        get
        {
            if (_deliveryRiskGrid.RowCount == 0) return string.Empty;
            var critical = _deliveryRiskGrid.AllRows.Count(r => string.Equals(r.DeliveryRisk, "Critical", StringComparison.OrdinalIgnoreCase));
            var atRisk = _deliveryRiskGrid.AllRows.Count(r => string.Equals(r.DeliveryRisk, "At Risk", StringComparison.OrdinalIgnoreCase));
            var overBudget = _deliveryRiskGrid.AllRows.Count(r => r.RemainingHours < 0.0);
            return string.Format(
                CultureInfo.CurrentCulture,
                "Critical {0:N0} | At Risk {1:N0} | " + DeliveryRiskOverLabel + " {2:N0}",
                critical, atRisk, overBudget);
        }
    }
    public ObservableCollection<TrendPayerRowVm> PagedTrendPayerRows => _trendPayerGrid.PagedRows;
    public Visibility TrendPayerVisibility => _trendPayerGrid.HasRows ? Visibility.Visible : Visibility.Collapsed;
    public string TrendPayerCountText => $"{_trendPayerGrid.RowCount:N0} projects";
    public bool CanGoToPreviousTrendPayerPage => _trendPayerGrid.CanGoPrev;
    public bool CanGoToNextTrendPayerPage => _trendPayerGrid.CanGoNext;
    public string TrendPayerPageText => _trendPayerGrid.PageText;
    public string TrendPayerSummaryText
    {
        get
        {
            if (_trendPayerGrid.RowCount == 0) return string.Empty;
            if (string.Equals(Title, "Billings (Invoiced) (latest 1 / 3 periods)", StringComparison.OrdinalIgnoreCase))
            {
                var billed = SumOrUnread(r => r.BilledAmount);
                var ar = SumOrUnread(r => r.ArOutstandingAmount);
                var highExposure = _trendPayerGrid.AllRows.Count(r => r.BilledAmount > AnalyticsThresholds.RoundingDollarFloor && (r.ArOutstandingAmount / r.BilledAmount) >= AnalyticsThresholds.HighCollectionRiskRatio);
                return string.Format(
                    CultureInfo.CurrentCulture,
                    "Invoiced {0} | AR outstanding {1} | AR/Invoiced {2} | High exposure projects {3}",
                    TrendPayerRowVm.Money(billed),
                    TrendPayerRowVm.Money(ar),
                    TrendPayerRowVm.Ratio(ar, billed),
                    ar is null ? "—" : highExposure.ToString("N0", CultureInfo.CurrentCulture));
            }

            if (string.Equals(Title, "AR Outstanding (Recent Months)", StringComparison.OrdinalIgnoreCase))
            {
                var ar = SumOrUnread(r => r.ArOutstandingAmount);
                var billed = SumOrUnread(r => r.BilledAmount);
                return string.Format(
                    CultureInfo.CurrentCulture,
                    "Outstanding AR {0} | AR/Invoiced of these projects {1}",
                    TrendPayerRowVm.Money(ar),
                    TrendPayerRowVm.Ratio(ar, billed));
            }

            var total = _trendPayerGrid.AllRows.Sum(r => r.Amount);
            var top5 = _trendPayerGrid.AllRows.OrderByDescending(r => r.Amount).Take(5).Sum(r => r.Amount);
            var top5Pct = Math.Abs(total) <= AnalyticsThresholds.RoundingDollarFloor ? 0.0 : top5 / Math.Abs(total);
            return string.Format(CultureInfo.CurrentCulture, "Total {0:C0} | Top 5 concentration {1}", total, PercentText.Share(top5Pct, total, "P1"));
        }
    }

    /// <summary>E1 (second review 21 Dec): the rows' total, or null when any row's amount could not be read.</summary>
    private double? SumOrUnread(Func<TrendPayerRow, double?> amount)
        => _trendPayerGrid.AllRows.Any(r => amount(r) is null) ? null : _trendPayerGrid.AllRows.Sum(r => amount(r) ?? 0);

    /// <summary>E1: the trends whose narrative is left out still say what was not read and which dates the rows are for;
    /// that used to vanish on opening or copying the detail.</summary>
    public Visibility TrendStatusVisibility
        => ShouldSuppressTrendNarrative(Kind, Title) ? StatusVisibility : Visibility.Collapsed;

    public MetricDetailVm(
        MetricKind kind,
        string title,
        string valueText,
        string subText,
        string statusMessage,
        string? lastUpdatedDisplay = null,
        double[]? trendValues = null,
        IReadOnlyList<KpiProjectDrilldownRow>? projectDrilldownRows = null,
        IReadOnlyList<KpiCashHistoryRow>? cashHistoryRows = null,
        IReadOnlyList<KpiCashAccountRow>? cashAccountRows = null,
        IReadOnlyList<KpiArOutstandingRow>? arOutstandingRows = null,
        IReadOnlyList<KpiArInvoiceRow>? arInvoiceRows = null,
        IReadOnlyList<KpiBacklogRow>? backlogRows = null,
        IReadOnlyList<KpiBillingsRow>? billingsRows = null,
        IReadOnlyList<KpiBudgetBurnRow>? budgetBurnRows = null,
        IReadOnlyList<KpiDeliveryRiskRow>? deliveryRiskRows = null,
        IReadOnlyList<KpiUtilizationRow>? utilizationRows = null,
        IReadOnlyList<TrendPayerRow>? trendPayerRows = null)
    {
        Kind = kind;
        KindLabel = kind switch
        {
            MetricKind.Kpi => "KPI",
            MetricKind.Trend => "Trend",
            MetricKind.Alert => "Alert",
            _ => "Metric"
        };

        Title = title ?? string.Empty;
        ValueText = valueText ?? string.Empty;
        ValueVisibility = string.IsNullOrWhiteSpace(ValueText) ? Visibility.Collapsed : Visibility.Visible;
        SubText = subText ?? string.Empty;
        StatusMessage = statusMessage ?? string.Empty;
        StatusVisibility = string.IsNullOrWhiteSpace(StatusMessage) ? Visibility.Collapsed : Visibility.Visible;

        var suppressNarrative = ShouldSuppressTrendNarrative(kind, Title);
        var defaultDefinition = kind switch
        {
            MetricKind.Kpi => "Snapshot of this KPI as of the last refresh. Click other cards to compare quickly.",
            MetricKind.Trend => "Recent movement of this metric over the points we already load. Use the sparkline to spot direction and volatility.",
            MetricKind.Alert => "A rule-based flag derived from existing loaded data. The message below explains what tripped the alert.",
            _ => "Metric details."
        };
        var defAndQuery = ResolveDefinitionAndQuery(kind, Title, defaultDefinition);
        Definition = suppressNarrative ? string.Empty : defAndQuery.DefinitionText;

        BulletPoints = suppressNarrative
            ? Array.Empty<string>()
            : BuildBullets(kind, SubText, StatusMessage, trendValues);

        if (trendValues != null && trendValues.Length >= 2)
        {
            TrendVisibility = Visibility.Visible;

            foreach (var p in SparklineBuilder.Build(trendValues, width: 200, height: 44))
                TrendPoints.Add(p);

            // Simple, non-invasive hint derived from what we already have.
            var finite = trendValues.Where(v => !double.IsNaN(v) && !double.IsInfinity(v)).ToArray();
            if (finite.Length >= 2)
            {
                double min = finite.Min();
                double max = finite.Max();
                var latest = finite[finite.Length - 1];
                TrendHint = string.Format(CultureInfo.CurrentCulture, "Min {0:N0} • Max {1:N0} • Points {2:N0}", min, max, trendValues.Length);
                TrendStats = string.Format(CultureInfo.CurrentCulture, "Latest {0:N0}", latest);
            }
            else
            {
                TrendHint = string.Format(CultureInfo.CurrentCulture, "Points {0:N0}", trendValues.Length);
                TrendStats = string.Empty;
            }
        }
        else
        {
            TrendVisibility = Visibility.Collapsed;
            TrendHint = string.Empty;
            TrendStats = string.Empty;
        }

        Facts = suppressNarrative
            ? Array.Empty<FactRow>()
            : BuildFacts(kind, lastUpdatedDisplay, trendValues);

        TechnicalQueryText = defAndQuery.TechnicalQueryText;
        TechnicalQueryVisibility = string.IsNullOrWhiteSpace(TechnicalQueryText) ? Visibility.Collapsed : Visibility.Visible;

        _projectGrid = new PaginatedGrid<KpiProjectDrilldownRow, ProjectDrilldownRowVm>(
            ProjectPageSize,
            rows => rows,
            r => new ProjectDrilldownRowVm(
                r.Wbs1,
                r.ProjectName,
                r.Pm,
                r.OverByHours,
                r.PercentEngUsed,
                r.PercentBilled,
                r.PercentBilledWithUnposted,
                r.HasUnpostedBilling,
                r.HasFee),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(ProjectDrilldownVisibility));
                OnPropertyChanged(nameof(ProjectDrilldownCountText));
            },
            nameof(PagedProjectDrilldownRows),
            nameof(CanGoToPreviousProjectPage),
            nameof(CanGoToNextProjectPage),
            nameof(ProjectPageText));
        _cashHistoryGrid = new UnpagedGrid<KpiCashHistoryRow, CashHistoryRowVm>(
            rows => rows.OrderByDescending(r => r.Period, StringComparer.Ordinal),
            r => new CashHistoryRowVm(r.Period, r.Total, r.Cad, r.Usa, r.Bcc),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(CashHistoryVisibility));
                OnPropertyChanged(nameof(CashHistoryCountText));
            },
            nameof(PagedCashHistoryRows));
        _cashAccountsGrid = new UnpagedGrid<KpiCashAccountRow, CashAccountRowVm>(
            rows => rows
                .OrderBy(r => r.Company ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Account ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Org ?? string.Empty, StringComparer.OrdinalIgnoreCase),
            r => new CashAccountRowVm(r.Company, r.Account, r.Org, r.Currency, r.Balance),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(CashAccountsVisibility));
                OnPropertyChanged(nameof(CashAccountsCountText));
            },
            nameof(PagedCashAccountRows));
        _arOutstandingGrid = new PaginatedGrid<KpiArOutstandingRow, ArOutstandingRowVm>(
            ArPageSize,
            rows => rows.OrderByDescending(r => r.Aged90Plus).ThenByDescending(r => r.Total),
            r => new ArOutstandingRowVm(
                r.Wbs1,
                r.ProjectName,
                r.Pm,
                r.Total,
                r.Current,
                r.Aged31To60,
                r.Aged61To90,
                r.Aged90Plus,
                r.OldestInvoiceDate),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(ArOutstandingVisibility));
                OnPropertyChanged(nameof(ArOutstandingCountText));
                OnPropertyChanged(nameof(ArAgingSummaryText));
            },
            nameof(PagedArOutstandingRows),
            nameof(CanGoToPreviousArPage),
            nameof(CanGoToNextArPage),
            nameof(ArPageText));
        _arInvoiceGrid = new PaginatedGrid<KpiArInvoiceRow, ArInvoiceRowVm>(
            ArInvoicePageSize,
            rows => rows.OrderByDescending(r => r.DaysPastDue).ThenByDescending(r => Math.Abs(r.Balance)),
            r => new ArInvoiceRowVm(
                r.Wbs1,
                r.ProjectName,
                r.Pm,
                r.Invoice,
                r.ClientId,
                r.ClientName,
                r.InvoiceDate,
                r.DueDate,
                r.DaysPastDue,
                r.Balance),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(ArInvoiceVisibility));
                OnPropertyChanged(nameof(ArInvoiceCountText));
            },
            nameof(PagedArInvoiceRows),
            nameof(CanGoToPreviousArInvoicePage),
            nameof(CanGoToNextArInvoicePage),
            nameof(ArInvoicePageText));
        _backlogGrid = new PaginatedGrid<KpiBacklogRow, BacklogRowVm>(
            BacklogPageSize,
            rows => rows.OrderByDescending(r => r.Backlog),
            r => new BacklogRowVm(
                r.Wbs1,
                r.ProjectName,
                r.Pm,
                r.Fee,
                r.FeeBilled,
                r.UnpostedFeeBilled,
                r.Backlog,
                r.PercentBilled,
                r.PercentBilledWithUnposted,
                r.HasUnpostedBilling),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(BacklogVisibility));
                OnPropertyChanged(nameof(BacklogCountText));
                OnPropertyChanged(nameof(BacklogSummaryText));
            },
            nameof(PagedBacklogRows),
            nameof(CanGoToPreviousBacklogPage),
            nameof(CanGoToNextBacklogPage),
            nameof(BacklogPageText));
        _billingsGrid = new PaginatedGrid<KpiBillingsRow, BillingsRowVm>(
            BillingsPageSize,
            rows => rows.OrderByDescending(r => r.FeeBilledWithUnposted),
            r => new BillingsRowVm(
                r.Wbs1,
                r.ProjectName,
                r.Pm,
                r.FeeBilled,
                r.UnpostedFeeBilled,
                r.Fee,
                r.PercentBilled,
                r.PercentBilledWithUnposted,
                r.ContributionPercent,
                r.HasUnpostedBilling,
                r.HasContribution),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(BillingsVisibility));
                OnPropertyChanged(nameof(BillingsCountText));
                OnPropertyChanged(nameof(BillingsSummaryText));
            },
            nameof(PagedBillingsRows),
            nameof(CanGoToPreviousBillingsPage),
            nameof(CanGoToNextBillingsPage),
            nameof(BillingsPageText));
        _budgetBurnGrid = new PaginatedGrid<KpiBudgetBurnRow, BudgetBurnRowVm>(
            BudgetBurnPageSize,
            rows => rows.OrderByDescending(r => r.PercentUsed),
            r => new BudgetBurnRowVm(
                r.Wbs1,
                r.ProjectName,
                r.Pm,
                r.EngHours,
                r.EngBudget,
                r.PercentUsed,
                r.RemainingHours),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(BudgetBurnVisibility));
                OnPropertyChanged(nameof(BudgetBurnCountText));
                OnPropertyChanged(nameof(BudgetBurnSummaryText));
            },
            nameof(PagedBudgetBurnRows),
            nameof(CanGoToPreviousBudgetBurnPage),
            nameof(CanGoToNextBudgetBurnPage),
            nameof(BudgetBurnPageText));
        _utilizationGrid = new PaginatedGrid<KpiUtilizationRow, UtilizationRowVm>(
            UtilizationPageSize,
            // 1-28 (third review): a job with corrections only has no share; it sorts last, not among the zeros.
            rows => rows.OrderByDescending(r => r.TotalHours > 0.0).ThenByDescending(r => r.UtilizationPct).ThenByDescending(r => r.TotalHours),
            r => new UtilizationRowVm(
                r.Wbs1,
                r.ProjectName,
                r.Pm,
                r.BillableHours,
                r.NonBillableHours,
                r.TotalHours,
                r.UtilizationPct),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(UtilizationVisibility));
                OnPropertyChanged(nameof(UtilizationCountText));
                OnPropertyChanged(nameof(UtilizationSummaryText));
            },
            nameof(PagedUtilizationRows),
            nameof(CanGoToPreviousUtilizationPage),
            nameof(CanGoToNextUtilizationPage),
            nameof(UtilizationPageText));
        _deliveryRiskGrid = new PaginatedGrid<KpiDeliveryRiskRow, DeliveryRiskRowVm>(
            DeliveryRiskPageSize,
            rows => rows
                .OrderByDescending(r => string.Equals(r.DeliveryRisk, "Critical", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(r => r.RemainingHours),
            r => new DeliveryRiskRowVm(
                r.Wbs1,
                r.ProjectName,
                r.Pm,
                r.DeliveryRisk,
                r.BudgetStatus,
                r.PercentEngUsed,
                r.RemainingHours),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(DeliveryRiskVisibility));
                OnPropertyChanged(nameof(DeliveryRiskCountText));
                OnPropertyChanged(nameof(DeliveryRiskSummaryText));
            },
            nameof(PagedDeliveryRiskRows),
            nameof(CanGoToPreviousDeliveryRiskPage),
            nameof(CanGoToNextDeliveryRiskPage),
            nameof(DeliveryRiskPageText));
        _trendPayerGrid = new PaginatedGrid<TrendPayerRow, TrendPayerRowVm>(
            TrendPayerPageSize,
            rows =>
            {
                if (string.Equals(Title, "Billings (Invoiced) (latest 1 / 3 periods)", StringComparison.OrdinalIgnoreCase))
                {
                    return rows
                        // D64 (Codex 20 Dec): open AR with no positive recent billing is the highest exposure, not 0%.
                        .OrderByDescending(r => r.BilledAmount > AnalyticsThresholds.RoundingDollarFloor
                            ? (r.ArOutstandingAmount / r.BilledAmount)
                            : (r.ArOutstandingAmount > AnalyticsThresholds.RoundingDollarFloor ? double.PositiveInfinity : 0.0))
                        .ThenByDescending(r => r.BilledAmount);
                }

                if (string.Equals(Title, "AR Outstanding (Recent Months)", StringComparison.OrdinalIgnoreCase))
                {
                    return rows
                        .OrderByDescending(r => r.ArOutstandingAmount)
                        .ThenByDescending(r => r.BilledAmount);
                }

                return rows
                    .OrderByDescending(r => r.Amount)
                    .ThenBy(r => r.PayerName ?? string.Empty, StringComparer.OrdinalIgnoreCase);
            },
            r => new TrendPayerRowVm(
                r.Wbs1,
                r.ProjectName,
                r.Pm,
                r.PayerName,
                r.Amount,
                r.BilledAmount,
                r.ArOutstandingAmount),
            OnPropertyChanged,
            () =>
            {
                OnPropertyChanged(nameof(TrendPayerVisibility));
                OnPropertyChanged(nameof(TrendPayerCountText));
                OnPropertyChanged(nameof(TrendPayerSummaryText));
            },
            nameof(PagedTrendPayerRows),
            nameof(CanGoToPreviousTrendPayerPage),
            nameof(CanGoToNextTrendPayerPage),
            nameof(TrendPayerPageText));

        _projectGrid.Load(projectDrilldownRows ?? Array.Empty<KpiProjectDrilldownRow>());
        _cashHistoryGrid.Load(cashHistoryRows ?? Array.Empty<KpiCashHistoryRow>());
        _cashAccountsGrid.Load(cashAccountRows ?? Array.Empty<KpiCashAccountRow>());
        // Row 10707, F16: the receivables reads name a project manager "Name (P0002)"; shown, and copied, as the name alone.
        var pmName = PmNames((arOutstandingRows ?? Array.Empty<KpiArOutstandingRow>()).Select(r => r.Pm)
            .Concat((arInvoiceRows ?? Array.Empty<KpiArInvoiceRow>()).Select(r => r.Pm))
            .Concat((trendPayerRows ?? Array.Empty<TrendPayerRow>()).Select(r => r.Pm)));
        _arOutstandingGrid.Load((arOutstandingRows ?? Array.Empty<KpiArOutstandingRow>()).Select(r => r with { Pm = pmName(r.Pm) }).ToList());
        _arInvoiceGrid.Load((arInvoiceRows ?? Array.Empty<KpiArInvoiceRow>()).Select(r => r with { Pm = pmName(r.Pm) }).ToList());
        _backlogGrid.Load(backlogRows ?? Array.Empty<KpiBacklogRow>());
        _billingsGrid.Load(billingsRows ?? Array.Empty<KpiBillingsRow>());
        BilledSplitJobs = (billingsRows ?? Array.Empty<KpiBillingsRow>()).Select(r => r.Wbs1).Where(w => !string.IsNullOrWhiteSpace(w)).ToList();
        _budgetBurnGrid.Load(budgetBurnRows ?? Array.Empty<KpiBudgetBurnRow>());
        _utilizationGrid.Load(utilizationRows ?? Array.Empty<KpiUtilizationRow>());
        _deliveryRiskGrid.Load(deliveryRiskRows ?? Array.Empty<KpiDeliveryRiskRow>());
        _trendPayerGrid.Load((trendPayerRows ?? Array.Empty<TrendPayerRow>()).Select(r => r with { Pm = pmName(r.Pm) }).ToList());
    }

    /// <summary>"Name (P0002)" as "Name", unless two people of <paramref name="shown"/> have that name: then the code tells them apart.
    /// Only a code with a digit in it is taken off, so a name that ends in brackets of its own stays whole.</summary>
    internal static Func<string?, string> PmNames(IEnumerable<string?> shown)
    {
        static (string Name, string Code) Parts(string? pm)
        {
            var m = System.Text.RegularExpressions.Regex.Match(pm ?? "", @"^(.+?) \(([^()\s]*[0-9][^()\s]*)\)$");
            return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : (pm ?? "", "");
        }

        var shared = shown.Select(Parts).Where(p => p.Code.Length > 0).Distinct()
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return pm => Parts(pm) is { Code.Length: > 0 } p && !shared.Contains(p.Name) ? p.Name : pm ?? "";
    }

    /// <summary>B4 (row 10464): the scope the figure was built for, when the tile is scoped; said in the copied text.</summary>
    public string ScopeLine { get; init; } = "";

    // Row 10572, part 10: the jobs whose billed to date this detail opens, and their US dollars split by the year invoiced
    // (read on demand by the window, FinancialsService.BilledSplitTextAsync). Empty for a detail with no billings rows and
    // when none of the jobs is a US-dollar job.
    public IReadOnlyList<string> BilledSplitJobs { get; private set; } = Array.Empty<string>();
    private string _fxSplitText = "";
    public string FxSplitText
    {
        get => _fxSplitText;
        set { if (SetField(ref _fxSplitText, value ?? "")) OnPropertyChanged(nameof(FxSplitVisibility)); }
    }
    public Visibility FxSplitVisibility => string.IsNullOrWhiteSpace(_fxSplitText) ? Visibility.Collapsed : Visibility.Visible;

    public string ToClipboardText()
    {
        var lines = new List<string>(64);
        lines.Add($"{KindLabel}: {OverBudgetNames.ShownTitle(Title)}".Trim());
        if (ScopeLine.Length > 0)
            lines.Add(ScopeLine);
        if (!string.IsNullOrWhiteSpace(ValueText))
            lines.Add(ValueText.Trim());
        if (TrendStatusVisibility == Visibility.Visible)
            lines.Add(StatusMessage.Trim());
        if (FxSplitVisibility == Visibility.Visible)
            lines.Add(FxSplitText.Trim());   // D68a (third review, 23 Dec): the US dollars by year were on the window and not in the copied text
        lines.Add("");
        lines.Add("Definition:");
        lines.Add(Definition.Trim());
        lines.Add("");
        lines.Add("Key points:");
        foreach (var b in BulletPoints.Where(s => !string.IsNullOrWhiteSpace(s)))
            lines.Add($"- {b.Trim()}");
        lines.Add("");
        lines.Add("Data points:");
        foreach (var f in Facts)
            lines.Add($"- {f.Key}: {f.Value}");
        if (_projectGrid.RowCount > 0)
        {
            lines.Add("");
            lines.Add("Project breakdown:");
            foreach (var row in _projectGrid.AllRows)
            {
                // Row 10707: the percents as the row on screen writes them (a dash for a job with no fee, no "-0.0%").
                var vm = new ProjectDrilldownRowVm(row.Wbs1 ?? "", row.ProjectName ?? "", row.Pm ?? "", row.OverByHours, row.PercentEngUsed, row.PercentBilled, row.PercentBilledWithUnposted, row.HasUnpostedBilling, row.HasFee);
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    // D68 (Codex 20 Dec): the billed % the grid shows (posted + unposted), with posted alongside.
                    "- {0} {1} | PM {2} | Over by {3:N1} hrs | Eng used {4} | Billed incl. unposted {5} (posted {6})",
                    row.Wbs1 ?? "",
                    row.ProjectName ?? "",
                    row.Pm ?? "",
                    row.OverByHours,
                    vm.PercentEngUsedText,
                    vm.PercentBilledWithUnpostedText,
                    vm.PercentBilledText));
            }
        }
        if (_cashHistoryGrid.RowCount > 0)
        {
            lines.Add("");
            lines.Add("Cash history:");
            foreach (var row in _cashHistoryGrid.AllRows)
            {
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    "- {0} | Total CAD-equivalent {1:C0} | CAD {2:C0} | USA {3:C0} USD | BCC {4:C0}",
                    FormatPeriod(row.Period),
                    row.Total,
                    row.Cad,
                    row.Usa,
                    row.Bcc));
            }
        }
        if (_cashAccountsGrid.RowCount > 0)
        {
            lines.Add("");
            lines.Add("Cash accounts:");
            foreach (var row in _cashAccountsGrid.AllRows)
            {
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    "- {0} {1} ({2}): {3:C0} {4}",
                    row.Company,
                    row.Account,
                    row.Org,
                    row.Balance,
                    row.CurrencyCode));
            }
        }
        if (_trendPayerGrid.RowCount > 0)
        {
            // D68 (Codex 20 Dec): every row (it used to stop at 25 without saying so), with the count stated.
            lines.Add("");
            lines.Add(string.Format(CultureInfo.CurrentCulture, "Project breakdown ({0:N0} rows):", _trendPayerGrid.RowCount));
            foreach (var row in _trendPayerGrid.AllRows)
            {
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    "- {0} | {1} {2} | PM {3} | {4:C0} | Invoiced {5} | AR {6}",
                    row.PayerName ?? "",
                    row.Wbs1 ?? "",
                    row.ProjectName ?? "",
                    row.Pm ?? "",
                    row.Amount,
                    TrendPayerRowVm.Money(row.BilledAmount),
                    TrendPayerRowVm.Money(row.ArOutstandingAmount)));
            }
        }
        if (_arOutstandingGrid.RowCount > 0)
        {
            // D68 (Codex 20 Dec): the AR breakdown was not copied at all.
            lines.Add("");
            lines.Add(string.Format(CultureInfo.CurrentCulture, "AR by project ({0:N0} rows):", _arOutstandingGrid.RowCount));
            foreach (var row in _arOutstandingGrid.AllRows)
            {
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    "- {0} {1} | PM {2} | Total {3:C0} | Current {4:C0} | 31-60 {5:C0} | 61-90 {6:C0} | 90+ {7:C0}",
                    row.Wbs1 ?? "", row.ProjectName ?? "", row.Pm ?? "",
                    row.Total, row.Current, row.Aged31To60, row.Aged61To90, row.Aged90Plus));
            }
        }
        if (_backlogGrid.RowCount > 0)
        {
            // D68 (Codex 20 Dec): the backlog breakdown was not copied at all.
            lines.Add("");
            lines.Add(string.Format(CultureInfo.CurrentCulture, "Backlog by project ({0:N0} rows):", _backlogGrid.RowCount));
            foreach (var row in _backlogGrid.AllRows)
            {
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    "- {0} {1} | PM {2} | Fee {3:C0} | Billed incl. unposted {4:C0} | Backlog {5:C0}",
                    row.Wbs1 ?? "", row.ProjectName ?? "", row.Pm ?? "",
                    row.Fee, row.FeeBilledWithUnposted, row.Backlog));
            }
        }
        // Second review 21 Dec, E11: these five lists were on the window but not in the copied text, and nothing said so.
        if (_arInvoiceGrid.RowCount > 0)
        {
            lines.Add("");
            lines.Add(string.Format(CultureInfo.CurrentCulture, "Invoices ({0:N0} rows):", _arInvoiceGrid.RowCount));
            foreach (var row in _arInvoiceGrid.AllRows)
            {
                var vm = new ArInvoiceRowVm(row.Wbs1, row.ProjectName, row.Pm, row.Invoice, row.ClientId, row.ClientName, row.InvoiceDate, row.DueDate, row.DaysPastDue, row.Balance);
                lines.Add($"- {vm.Wbs1} {vm.ProjectName} | PM {vm.Pm} | Invoice {vm.Invoice} | {vm.ClientDisplay} | Invoiced {vm.InvoiceDateText} | Due {vm.DueDateText} | Age in days {vm.DaysPastDueText} (from the due date, else the invoice date) | Open balance {vm.BalanceText}");
            }
        }
        if (_billingsGrid.RowCount > 0)
        {
            lines.Add("");
            lines.Add(string.Format(CultureInfo.CurrentCulture, "Billings by project ({0:N0} rows):", _billingsGrid.RowCount));
            foreach (var row in _billingsGrid.AllRows)
            {
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    "- {0} {1} | PM {2} | Billed incl. unposted {3:C0} | Fee {4:C0} | % billed {5} | % of total billed {6}",
                    row.Wbs1, row.ProjectName, row.Pm,
                    row.FeeBilledWithUnposted, row.Fee, PercentText.Share(row.PercentBilledWithUnposted, row.Fee, "P1"), row.HasContribution ? PercentText.Of(row.ContributionPercent, "P1") : PercentText.None));
            }
        }
        if (_budgetBurnGrid.RowCount > 0)
        {
            lines.Add("");
            lines.Add(string.Format(CultureInfo.CurrentCulture, "Budget burn by project, engineering + drafting ({0:N0} rows):", _budgetBurnGrid.RowCount));
            foreach (var row in _budgetBurnGrid.AllRows)
            {
                // Row 10707: the budget and its share as the row on screen writes them (a dash with no budget).
                var vm = new BudgetBurnRowVm(row.Wbs1, row.ProjectName, row.Pm, row.EngHours, row.EngBudget, row.PercentUsed, row.RemainingHours);
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    "- {0} {1} | PM {2} | Hours {3:N1} | Budget {4} | Used {5} | Remaining {6:N1} hrs",
                    row.Wbs1, row.ProjectName, row.Pm,
                    row.EngHours, vm.EngBudgetText, vm.PercentUsedText, row.RemainingHours));
            }
        }
        if (_utilizationGrid.RowCount > 0)
        {
            lines.Add("");
            lines.Add(string.Format(CultureInfo.CurrentCulture, "Utilization by project ({0:N0} rows):", _utilizationGrid.RowCount));
            foreach (var row in _utilizationGrid.AllRows)
            {
                var vm = new UtilizationRowVm(row.Wbs1, row.ProjectName, row.Pm, row.BillableHours, row.NonBillableHours, row.TotalHours, row.UtilizationPct);
                lines.Add($"- {vm.Wbs1} {vm.ProjectName} | PM {vm.Pm} | Billable {vm.BillableHoursText} hrs | Non-billable {vm.NonBillableHoursText} hrs | Total {vm.TotalHoursText} hrs | Utilization {vm.UtilizationPctText}");
            }
        }
        if (_deliveryRiskGrid.RowCount > 0)
        {
            lines.Add("");
            lines.Add(string.Format(CultureInfo.CurrentCulture, "Delivery risk by project ({0:N0} rows):", _deliveryRiskGrid.RowCount));
            foreach (var row in _deliveryRiskGrid.AllRows)
            {
                // Row 10707: the share as the row on screen writes it (a dash with no budget).
                var vm = new DeliveryRiskRowVm(row.Wbs1, row.ProjectName, row.Pm, row.DeliveryRisk, row.BudgetStatus, row.PercentEngUsed, row.RemainingHours);
                lines.Add(string.Format(
                    CultureInfo.CurrentCulture,
                    "- {0} {1} | PM {2} | {3} | {4} | Engineering used {5} | Engineering remaining {6:N1} hrs",
                    row.Wbs1, row.ProjectName, row.Pm,
                    row.DeliveryRisk, row.BudgetStatus, vm.PercentUsedText, row.RemainingHours));
            }
        }
        if (!string.IsNullOrWhiteSpace(TechnicalQueryText))
        {
            lines.Add("");
            lines.Add("Technical detail (for the accounting team):");
            lines.Add(TechnicalQueryText.TrimEnd());
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static IReadOnlyList<string> BuildBullets(MetricKind kind, string subText, string statusMessage, double[]? trendValues)
    {
        var bullets = new List<string>(12);

        void addFrom(string raw)
        {
            foreach (var s in SplitBullets(raw))
            {
                if (!string.IsNullOrWhiteSpace(s))
                    bullets.Add(s.Trim());
            }
        }

        switch (kind)
        {
            case MetricKind.Alert:
                addFrom(subText);
                break;
            case MetricKind.Trend:
                addFrom(statusMessage);
                if (trendValues != null && trendValues.Length >= 2)
                    bullets.Add(string.Format(CultureInfo.CurrentCulture, "Points loaded: {0:N0}", trendValues.Length));
                break;
            default:
                addFrom(subText);
                addFrom(statusMessage);
                break;
        }

        if (bullets.Count == 0)
            bullets.Add("No additional notes.");

        return bullets;
    }

    private static IReadOnlyList<FactRow> BuildFacts(MetricKind kind, string? lastUpdatedDisplay, double[]? trendValues)
    {
        var facts = new List<FactRow>(12);

        if (trendValues != null && trendValues.Length >= 2)
        {
            var finite = trendValues.Where(v => !double.IsNaN(v) && !double.IsInfinity(v)).ToArray();
            facts.Add(new FactRow("Points", trendValues.Length.ToString("N0", CultureInfo.CurrentCulture)));
            if (finite.Length >= 2)
            {
                double min = finite.Min();
                double max = finite.Max();
                double latest = finite[finite.Length - 1];
                facts.Add(new FactRow("Min", min.ToString("N0", CultureInfo.CurrentCulture)));
                facts.Add(new FactRow("Max", max.ToString("N0", CultureInfo.CurrentCulture)));
                facts.Add(new FactRow("Latest", latest.ToString("N0", CultureInfo.CurrentCulture)));
            }
        }

        return facts;
    }

    private static bool ShouldSuppressTrendNarrative(MetricKind kind, string title)
    {
        if (kind != MetricKind.Trend || string.IsNullOrWhiteSpace(title))
            return false;

        return string.Equals(title, "Billings (Invoiced) (latest 1 / 3 periods)", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(title, "AR Outstanding (Recent Months)", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(title, "Delivery Risk (Critical Count)", StringComparison.OrdinalIgnoreCase);
    }

    private static (string DefinitionText, string TechnicalQueryText) ResolveDefinitionAndQuery(MetricKind kind, string title, string defaultDefinition)
    {
        if (string.IsNullOrWhiteSpace(title))
            return (defaultDefinition, string.Empty);

        var normalizedTitle = title.Trim();
        var key = (kind, normalizedTitle) switch
        {
            (MetricKind.Kpi, "Cash Position") => "Exec_CashPosition",
            (MetricKind.Kpi, "Liquidity (Cash + AR)") => "Exec_Liquidity",
            (MetricKind.Kpi, "AR Outstanding") => "Exec_ArOutstanding",
            (MetricKind.Kpi, "AR > 60 Days") => "Exec_ArOver60",
            (MetricKind.Kpi, "Backlog") => "Exec_Backlog",
            (MetricKind.Kpi, "Billings To Date") => "Exec_BillingsToDate",
            (MetricKind.Kpi, "Net Multiplier") => "Exec_NetMultiplier",
            (MetricKind.Kpi, "Labor Margin (T12mo)") => "Exec_NetProfit",
            (MetricKind.Kpi, "Net Income (T12mo)") => "Exec_GlNetIncome",
            (MetricKind.Kpi, "Days Sales Outstanding") => "Exec_Dso",
            (MetricKind.Kpi, "Portfolio Delivery Risk") => "PortfolioDeliveryHealth",
            (MetricKind.Kpi, "Projects Over Budget") => "Exec_ProjectsOverBudget",
            (MetricKind.Kpi, "Utilization") => "Exec_Utilization30",

            (MetricKind.Trend, "Billings (Invoiced) (latest 1 / 3 periods)") => "Exec_Billed3090",
            (MetricKind.Trend, "AR Outstanding (Recent Months)") => "Exec_ArOutstandingRecent",
            (MetricKind.Trend, "Delivery Risk (Critical Count)") => "Exec_DeliveryRiskCriticalCount",

            (MetricKind.Alert, "AR > 60 Days") => "Alert_ArOver60",
            (MetricKind.Alert, "Projects Over Budget") => "Alert_ProjectsOverBudget",
            (MetricKind.Alert, "Backlog Trend") => "Alert_BacklogDeclining",
            (MetricKind.Alert, "Billing Lagging Burn") => "Alert_BillingLaggingBurn",
            _ => string.Empty
        };

        if (string.IsNullOrWhiteSpace(key))
            return (defaultDefinition, string.Empty);

        if (!FinancialMetricDefinitions.Definitions.TryGetValue(key, out var def) || def == null)
            return (defaultDefinition, string.Empty);

        var definition = string.IsNullOrWhiteSpace(def.Description) ? defaultDefinition : def.Description.Trim();
        return (definition, def.TechnicalDetail.Trim());
    }

    public void GoToPreviousProjectPage()
    {
        _projectGrid.PrevPage();
    }

    public void GoToNextProjectPage()
    {
        _projectGrid.NextPage();
    }

    public void GoToPreviousArPage()
    {
        _arOutstandingGrid.PrevPage();
    }

    public void GoToNextArPage()
    {
        _arOutstandingGrid.NextPage();
    }

    public void GoToPreviousArInvoicePage()
    {
        _arInvoiceGrid.PrevPage();
    }

    public void GoToNextArInvoicePage()
    {
        _arInvoiceGrid.NextPage();
    }

    public void GoToPreviousBacklogPage()
    {
        _backlogGrid.PrevPage();
    }

    public void GoToNextBacklogPage()
    {
        _backlogGrid.NextPage();
    }

    public void GoToPreviousBillingsPage()
    {
        _billingsGrid.PrevPage();
    }

    public void GoToNextBillingsPage()
    {
        _billingsGrid.NextPage();
    }

    public void GoToPreviousBudgetBurnPage()
    {
        _budgetBurnGrid.PrevPage();
    }

    public void GoToNextBudgetBurnPage()
    {
        _budgetBurnGrid.NextPage();
    }

    public void GoToPreviousUtilizationPage()
    {
        _utilizationGrid.PrevPage();
    }

    public void GoToNextUtilizationPage()
    {
        _utilizationGrid.NextPage();
    }

    public void GoToPreviousDeliveryRiskPage()
    {
        _deliveryRiskGrid.PrevPage();
    }

    public void GoToNextDeliveryRiskPage()
    {
        _deliveryRiskGrid.NextPage();
    }

    public void GoToPreviousTrendPayerPage()
    {
        _trendPayerGrid.PrevPage();
    }

    public void GoToNextTrendPayerPage()
    {
        _trendPayerGrid.NextPage();
    }

    private static string FormatPeriod(string period) => PrSummaryPeriod.Label(period);

    private static IEnumerable<string> SplitBullets(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            yield break;

        // Prefer explicit separators; avoid over-splitting sentences.
        var text = raw.Replace("\r\n", "\n").Trim();

        if (text.Contains('\n'))
        {
            foreach (var s in text.Split('\n'))
            {
                var t = s.Trim().TrimStart('•', '-', '*').Trim();
                if (!string.IsNullOrWhiteSpace(t))
                    yield return t;
            }
            yield break;
        }

        if (text.Contains('•'))
        {
            foreach (var s in text.Split('•'))
            {
                var t = s.Trim().TrimStart('-', '*').Trim();
                if (!string.IsNullOrWhiteSpace(t))
                    yield return t;
            }
            yield break;
        }

        yield return text;
    }
}

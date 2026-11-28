#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using Kor.Operations.Core;

namespace Kor.Operations.PMTools.Inspections
{
    /// <summary>One bar of the monthly chart.</summary>
    internal sealed record InspectionBar(string Series, int? Value, double Height, Brush Fill)
    {
        public string ValueText => Value?.ToString("N0", CultureInfo.InvariantCulture) ?? "–";
        public string Tooltip => Series + ": " + (Value is null ? "not available" : ValueText);
    }

    /// <summary>One month of the chart: three bars side by side.</summary>
    internal sealed record InspectionMonthBars(string Label, IReadOnlyList<InspectionBar> Bars);

    /// <summary>The Inspections window: three counts by month and by project for a date range.</summary>
    internal sealed class InspectionsViewModel : ObservableObject
    {
        internal static readonly Brush BookingsBrush = Frozen(0xFF, 0x5B, 0x35);   // KOR orange, as the reference chart
        internal static readonly Brush DaysBrush = Frozen(0x8A, 0x97, 0xA2);       // slate grey
        internal static readonly Brush ReportsBrush = Frozen(0x3F, 0x53, 0x64);    // KOR slate
        internal const double ChartHeight = 150;

        private readonly IInspectionsDataSource _source;
        private readonly Func<DateOnly> _today;
        private DateTime? _fromDate;
        private DateTime? _toDate;
        private bool _isBusy;
        private string _status = string.Empty;
        private InspectionsSummary? _summary;

        public InspectionsViewModel(IInspectionsDataSource source, Func<DateOnly>? today = null)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _today = today ?? (() => DateOnly.FromDateTime(DateTime.Today));
            var t = _today();
            _fromDate = new DateTime(2026, 6, 1);
            _toDate = t.ToDateTime(TimeOnly.MinValue);
        }

        public DateTime? FromDate { get => _fromDate; set => SetField(ref _fromDate, value); }
        public DateTime? ToDate { get => _toDate; set => SetField(ref _toDate, value); }
        public bool IsBusy { get => _isBusy; private set { if (SetField(ref _isBusy, value)) OnPropertyChanged(nameof(CanExport)); } }
        public string Status { get => _status; private set => SetField(ref _status, value); }
        public InspectionsSummary? Summary { get => _summary; private set { if (SetField(ref _summary, value)) OnPropertyChanged(nameof(CanExport)); } }
        public bool CanExport => !IsBusy && Summary is not null;

        public string BookingsTotalText => TotalText(Summary?.BookingsTotal, Summary?.Bookings.IsAvailable);
        public string DaysChargedTotalText => TotalText(Summary?.DaysChargedTotal, Summary?.DaysCharged.IsAvailable);
        public string ReportsTotalText => TotalText(Summary?.ReportsTotal, Summary?.Reports.IsAvailable);
        public string BookingsNote => Summary?.Bookings.Unavailable ?? "Booked through the booking site, not cancelled";
        public string DaysChargedNote => Summary?.DaysCharged.Unavailable ?? "Project-days with inspection time in Deltek";
        public string ReportsNote => Summary?.Reports.Unavailable ?? ReportsCoverage(Summary);

        /// <summary>The line under the totals: how many jobs shown are over their inspection allowance, or that it could not be read.</summary>
        public string OverAllowanceText => OverAllowanceLine(Summary);

        internal static string OverAllowanceLine(InspectionsSummary? s)
        {
            if (s is null) return string.Empty;
            if (s.OverAllowanceCount is not { } n) return "Inspection allowances could not be read, so no job is checked against its allowance.";
            return n == 1 ? "1 job over its inspection allowance" : n.ToString("N0", CultureInfo.InvariantCulture) + " jobs over their inspection allowance";
        }

        /// <summary>The plain list of anything that could not be read, shown above the totals. Empty when every source was read.</summary>
        public string UnavailableBanner => Summary is null ? string.Empty
            : string.Join("\n", new[] { Summary.Bookings.Unavailable, Summary.DaysCharged.Unavailable, Summary.Reports.Unavailable, Summary.Allowances.Unavailable }.Where(s => !string.IsNullOrEmpty(s)));
        public bool HasUnavailable => UnavailableBanner.Length > 0;

        public ObservableCollection<InspectionMonthBars> MonthBars { get; } = new();
        public ObservableCollection<InspectionMonthRow> Months { get; } = new();
        public ObservableCollection<InspectionProjectRow> Projects { get; } = new();

        public async Task RefreshAsync(CancellationToken ct = default)
        {
            if (FromDate is not { } f || ToDate is not { } t) { Status = "Pick a start and an end date."; return; }
            var from = DateOnly.FromDateTime(f);
            var to = DateOnly.FromDateTime(t);
            if (to < from) { Status = "The end date is before the start date."; return; }

            IsBusy = true;
            Status = "Reading bookings, Deltek and the reports lists...";
            try
            {
                var today = _today();
                var bookingsTask = _source.LoadBookingsAsync(from, to, ct);
                var daysTask = _source.LoadDaysChargedAsync(from, to, today, ct);
                var reportsTask = _source.LoadReportsAsync(from, to, ct);
                var allowancesTask = _source.LoadAllowancesAsync(today, ct);
                var bookings = await bookingsTask.ConfigureAwait(true);
                var (days, names) = await daysTask.ConfigureAwait(true);
                var reports = await reportsTask.ConfigureAwait(true);
                var allowances = await allowancesTask.ConfigureAwait(true);
                Apply(InspectionsSummary.Build(from, to, bookings, days, reports, names, allowances));
            }
            finally
            {
                IsBusy = false;
            }
        }

        internal void Apply(InspectionsSummary summary)
        {
            Summary = summary;
            FromDate = summary.From.ToDateTime(TimeOnly.MinValue);   // the pickers always show the range the figures are for
            ToDate = summary.To.ToDateTime(TimeOnly.MinValue);
            Months.Clear();
            foreach (var m in summary.Months) Months.Add(m);
            Projects.Clear();
            foreach (var p in summary.Projects) Projects.Add(p);

            var max = summary.Months.SelectMany(m => new[] { m.Bookings ?? 0, m.DaysCharged ?? 0, m.Reports ?? 0 }).DefaultIfEmpty(0).Max();
            double H(int? v) => v is { } x && max > 0 ? Math.Max(1, x * ChartHeight / max) : 0;
            MonthBars.Clear();
            foreach (var m in summary.Months)
            {
                MonthBars.Add(new InspectionMonthBars(m.Month.ToString("MMM yy", CultureInfo.InvariantCulture), new[]
                {
                    new InspectionBar("Bookings", m.Bookings, H(m.Bookings), BookingsBrush),
                    new InspectionBar("Days charged", m.DaysCharged, H(m.DaysCharged), DaysBrush),
                    new InspectionBar(m.ReportsNotYetListed ? "Reports issued (not listed yet)" : "Reports issued", m.Reports, H(m.Reports), ReportsBrush),
                }));
            }

            OnPropertyChanged(nameof(BookingsTotalText));
            OnPropertyChanged(nameof(DaysChargedTotalText));
            OnPropertyChanged(nameof(ReportsTotalText));
            OnPropertyChanged(nameof(BookingsNote));
            OnPropertyChanged(nameof(DaysChargedNote));
            OnPropertyChanged(nameof(ReportsNote));
            OnPropertyChanged(nameof(OverAllowanceText));
            OnPropertyChanged(nameof(UnavailableBanner));
            OnPropertyChanged(nameof(HasUnavailable));

            var flagged = summary.Flagged.Count;
            Status = string.Create(CultureInfo.InvariantCulture,
                $"{summary.Projects.Count} projects, {flagged} flagged. {RangeText(summary.From, summary.To)}.");
        }

        internal static string RangeText(DateOnly from, DateOnly to)
            => from.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) + " to " + to.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

        private static string TotalText(int? total, bool? available)
            => available == false ? "n/a" : total?.ToString("N0", CultureInfo.InvariantCulture) ?? "–";

        private static string ReportsCoverage(InspectionsSummary? s)
        {
            if (s is null) return "Field-review reports in the monthly lists";
            var waiting = s.MonthsAwaitingReports;
            if (waiting.Count == 0) return "Field-review reports in the monthly lists";
            var first = waiting[0];
            return "Not yet listed for " + string.Join(", ", waiting.Select(m => m.ToString("MMMM", CultureInfo.InvariantCulture)))
                   + "; " + first.ToString("MMMM", CultureInfo.InvariantCulture) + "'s list is written on 1 "
                   + first.AddMonths(1).ToString("MMMM", CultureInfo.InvariantCulture);
        }

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}

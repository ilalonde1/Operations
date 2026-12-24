#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Kor.Operations.PMTools
{
    public sealed class DayProjectEntry
    {
        public string Wbs1 { get; set; } = "";
        public string ProjectName { get; set; } = "";
        public double Hours { get; set; }
        public double BillableHours { get; set; }
        /// <summary>D44 (Codex 20 Dec): no billable hours by the parent grid's test (labour code not 70/80 and WBS1 a real
        /// job, read in the calendar SQL), so admin on a real job and 99-, 9-letter and letter codes are overhead here too;
        /// it used to be only WBS1 starting 99999.</summary>
        public bool IsOverhead => Math.Abs(BillableHours) < 0.005;
    }

    public sealed class CalendarDayCell : INotifyPropertyChanged
    {
        private DateTime _date;
        private string _dayLabel = "";
        private double _totalHours;
        private bool _hasOverhead;
        private bool _isEmpty = true;
        private bool _isOutsideMonth;
        private List<DayProjectEntry> _projects = new();
        private List<BarSegment> _segments = new();

        public event PropertyChangedEventHandler? PropertyChanged;

        public DateTime Date
        {
            get => _date;
            set
            {
                _date = value;
                OnPropertyChanged();
            }
        }

        public string DayLabel
        {
            get => _dayLabel;
            set
            {
                _dayLabel = value;
                OnPropertyChanged();
            }
        }

        public double TotalHours
        {
            get => _totalHours;
            set
            {
                _totalHours = value;
                OnPropertyChanged();
            }
        }

        public bool HasOverhead
        {
            get => _hasOverhead;
            set
            {
                _hasOverhead = value;
                OnPropertyChanged();
            }
        }

        public bool IsEmpty
        {
            get => _isEmpty;
            set
            {
                _isEmpty = value;
                OnPropertyChanged();
            }
        }

        public bool IsOutsideMonth
        {
            get => _isOutsideMonth;
            set
            {
                _isOutsideMonth = value;
                OnPropertyChanged();
            }
        }

        public List<DayProjectEntry> Projects
        {
            get => _projects;
            set
            {
                _projects = value;
                OnPropertyChanged();
            }
        }

        public List<BarSegment> Segments
        {
            get => _segments;
            set
            {
                _segments = value;
                OnPropertyChanged();
            }
        }

        public string OverflowLabel { get; set; } = "";
        public string OverflowTooltip { get; set; } = "";
        public bool IsWeekend { get; set; }
        public double BillablePct { get; set; }
        public string BillablePctLabel { get; set; } = "";
        public double BillableBarWidth { get; set; }
        public double UnbillableBarWidth { get; set; }

        /// <summary>Fills this day from its project entries (out of BuildMonth so it can be tested).
        /// D44 (Codex 20 Dec): hours are signed (a -2 correction nets against +8: the day shows 6, as the grid adds it);
        /// billable % is the day's billable hours (the parent grid's test) over its net hours; bar
        /// widths and shares use the size of each entry, so a correction never draws a negative width.
        /// D44 (third review, 23 Dec): the percent is the one Staff Utilization shows for the same hours (+8 billable and -2 overhead
        /// is 133%, it said 100%); only the two widths are held to 0-100.</summary>
        public void Fill(List<DayProjectEntry> entries, double maxProjectHours)
        {
            var totalHours = entries.Sum(x => x.Hours);
            var sizeTotal = entries.Sum(x => Math.Abs(x.Hours));
            if (maxProjectHours <= 0) maxProjectHours = 1;
            var ordered = entries
                .OrderBy(x => x.IsOverhead)
                .ThenByDescending(x => x.Hours)
                .ToList();
            var visibleSegments = ordered.Take(5).ToList();

            Projects = ordered;
            TotalHours = totalHours;
            HasOverhead = ordered.Any(x => x.IsOverhead);
            var billableHours = ordered.Sum(x => x.BillableHours);
            BillablePct = totalHours > 0 ? billableHours / totalHours : 0;
            // Hours that net to zero or less have no share to give: a dash, not "0% billable" (row 10464).
            BillablePctLabel = $"{(totalHours > 0 ? BillablePct.ToString("P0") : "—")} billable ({billableHours:0.0} of {totalHours:0.0} hrs)";
            BillableBarWidth = Math.Clamp(BillablePct, 0.0, 1.0) * 100.0;
            UnbillableBarWidth = 100.0 - BillableBarWidth;
            IsEmpty = false;
            OverflowLabel = ordered.Count > 5 ? $"+{ordered.Count - 5} more" : "";
            OverflowTooltip = string.Join("\n", ordered.Skip(5).Select(x => $"{TruncateName(x.ProjectName, 24)}  {x.Hours:0.0} hrs"));
            Segments = visibleSegments.Select(x => new BarSegment
            {
                Proportion = sizeTotal <= 0 ? 0 : Math.Abs(x.Hours) / sizeTotal,
                Wbs1 = x.Wbs1,
                TooltipText = $"{x.ProjectName}: {x.Hours:0.0} hrs",
                IsOverhead = x.IsOverhead,
                WidthPx = Math.Min(1.0, Math.Abs(x.Hours) / maxProjectHours) * 70.0,
                ShortLabel = $"{TruncateName(x.ProjectName, 18)}  {x.Hours:0.0}",
            }).ToList();
        }

        internal static string TruncateName(string name, int max)
        {
            if (name.Length <= max) return name;
            return name.Substring(0, max - 1) + "";
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public sealed class BarSegment
    {
        public double Proportion { get; set; }
        public string Wbs1 { get; set; } = "";
        public string TooltipText { get; set; } = "";
        public bool IsOverhead { get; set; }
        public double WidthPx { get; set; }
        public string ShortLabel { get; set; } = "";
    }
}

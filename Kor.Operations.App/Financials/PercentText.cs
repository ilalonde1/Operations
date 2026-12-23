#nullable enable
using System;
using System.Globalization;
using System.Linq;
using System.Windows.Data;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// Row 10707, F14: how a Financials screen writes a percent. A share of nothing is a dash, not "0%"; a figure that rounds to zero is
    /// "0%", never "-0%"; every other figure reads as "P0" or "P1" writes it. Text only: a grid sorts on the number (SortMemberPath).
    /// </summary>
    public static class PercentText
    {
        internal const string None = UtilizationRow.NoBudgetDash;

        /// <summary>For a binding whose figure always has something to divide by, or is null when it has not.</summary>
        public static readonly IValueConverter Whole = new PercentConverter("P0");
        public static readonly IValueConverter OneDecimal = new PercentConverter("P1");

        internal static string Of(double value, string format = "P0") => NoMinusZero(value.ToString(format, CultureInfo.CurrentCulture), 0.0.ToString(format, CultureInfo.CurrentCulture));

        internal static string Of(decimal value, string format = "P0") => NoMinusZero(value.ToString(format, CultureInfo.CurrentCulture), 0m.ToString(format, CultureInfo.CurrentCulture));

        /// <param name="whole">What <paramref name="value"/> is a share of: a dash when it is nothing.</param>
        internal static string Share(double value, double whole, string format = "P0")
            => Math.Abs(whole) > AnalyticsThresholds.RoundingDollarFloor ? Of(value, format) : None;

        /// <summary>Hours of a budget: a dash when there is no budget, beside a "no budget" or a dash in the columns that rest on it.</summary>
        internal static string BudgetHours(double hours) => hours > 0 ? hours.ToString("N1", CultureInfo.CurrentCulture) : None;

        private static string NoMinusZero(string text, string zero) => text.Any(c => c is >= '1' and <= '9') ? text : zero;

        private sealed class PercentConverter : IValueConverter
        {
            private readonly string _format;
            public PercentConverter(string format) => _format = format;

            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
            {
                double d => Of(d, _format),
                decimal m => Of(m, _format),
                _ => "",
            };

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
        }
    }
}

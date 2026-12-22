#nullable enable
using System;
using System.Globalization;
using System.Windows.Data;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// The revenue forecast's month label. Bound to the whole <see cref="RevenueMonthRow"/>: "Actual", "Actual (partial, left
    /// out of the baseline)" or "Forecast", matching the chart's three colours (D94, Codex 20 Dec: a partial month was
    /// called plain "Actual" in the table). A bare bool still gives Actual / Forecast.
    /// </summary>
    internal sealed class BoolToActualLabelConverter : IValueConverter
    {
        internal const string Actual = "Actual";
        internal const string Partial = "Actual (partial, left out of the baseline)";
        internal const string Forecast = "Forecast";

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
        {
            RevenueMonthRow m => !m.IsActual ? Forecast : m.IsPartial ? Partial : Actual,
            bool b => b ? Actual : Forecast,
            _ => Forecast,
        };

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}

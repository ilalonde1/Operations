#nullable enable
using System;
using System.Globalization;
using System.Windows.Data;
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// The Low earning rate row: true when a job that HAS a rate earns less than the limit.
    /// values: [0] the job's net fee per hour, [1] the limit, [2] HoursIncomplete (labour before 2019: no rate),
    /// [3] its production hours (none: no rate). Row 10574, item 4: the test was "rate above 0", which read a job whose
    /// supplier costs are at or above its fee (a rate of zero or less, the lowest earners of all) as a job with no rate,
    /// so 10 of 169 rows stayed unmarked. Only a job with no rate is left out now.
    /// </summary>
    public sealed class LessThanConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length == 4 && values[0] is double a && values[1] is double b && b > 0
                && values[2] is bool hoursIncomplete && values[3] is double productionHours)
                return !hoursIncomplete && Math.Abs(productionHours) > AnalyticsThresholds.RoundingDollarFloor && a < b;
            return false;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Returns true if values[0] &gt; values[1].</summary>
    public sealed class GreaterThanConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length == 2 && values[0] is double a && values[1] is double b)
                return a > b;
            return false;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}

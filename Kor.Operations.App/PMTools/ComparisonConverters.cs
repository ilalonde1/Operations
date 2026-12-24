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
    /// 3-11a (third review, 23 Dec): [4] whether any job had a rate to take the limit from. The test was "limit above 0", so with enough
    /// losses to bring the quartile to zero or below, the worst jobs were not marked. Without [4] a limit of 0 means none.
    /// </summary>
    public sealed class LessThanConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length is 4 or 5 && values[0] is double a && values[1] is double b
                && values[2] is bool hoursIncomplete && values[3] is double productionHours)
            {
                var hasLimit = values.Length == 5 ? values[4] is true : b != 0;
                return hasLimit && !hoursIncomplete && Math.Abs(productionHours) > AnalyticsThresholds.RoundingDollarFloor && a < b;
            }
            return false;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// 3-14, 3-19, 3-22 (third review, 23 Dec): a figure that is a share or a rate OF something. values: [0] the figure, [1] what it is
    /// divided by, [2] optional, true when the job has no rate at all (labour before 2019). A dash when there is nothing to divide by; a
    /// true zero over a real base is 0. The parameter is the number format ("P0" when not given).
    /// </summary>
    public sealed class FigureOrDashConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length < 2 || values[0] is not double figure || values[1] is not double whole) return "";
            if (values.Length > 2 && values[2] is true) return PercentText.None;
            var format = parameter as string ?? "P0";
            // A figure that is not zero has a base, whatever stands for it here (a group with hours and suppliers and no fee has a net rate below zero).
            return figure != 0 ? PercentText.Of(figure, format) : PercentText.Share(figure, whole, format);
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

#nullable enable
using System;
using System.Globalization;
using System.Windows.Data;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// Multi-value converter that scales a revenue value to a bar height in pixels.
    /// Inputs: [0] = month revenue (double), [1] = chart scale (double: the largest month, either sign).
    /// Output: pixel height (double) clamped to [1, MaxHeight] when the value is on this converter's side of zero, else 0.
    /// D94 (Codex 20 Dec): the chart has a zero line; <see cref="Negative"/> = true draws the part below it, so a negative
    /// month (credits over billings) no longer renders like an empty one.
    /// </summary>
    internal sealed class RevenueBarHeightConverter : IMultiValueConverter
    {
        public double MaxHeight { get; set; } = 180;
        public bool Negative { get; set; }

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values == null || values.Length < 2) return 0.0;
            if (values[0] is not double revenue || values[1] is not double max) return 0.0;
            var signed = Negative ? -revenue : revenue;
            if (max <= 0 || signed <= 0) return 0.0;
            var ratio = signed / max;
            return Math.Max(1.0, ratio * MaxHeight);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}

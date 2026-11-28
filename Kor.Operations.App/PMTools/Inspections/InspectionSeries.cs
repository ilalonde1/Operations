#nullable enable
using System.Windows.Media;

namespace Kor.Operations.PMTools.Inspections
{
    /// <summary>
    /// One of the page's three series: its name and its one colour, used by the window's chart and total swatches
    /// and by the PDF's chart and legend alike (review D14: they were defined in three places and disagreed, days
    /// charged #8A97A2 on screen against #B9C2CA in the PDF). The PDF's line width and dash live here too.
    /// </summary>
    internal sealed class InspectionSeries
    {
        public static readonly InspectionSeries Bookings = new("Bookings", "#FF5B35", 3, null);        // KOR orange
        public static readonly InspectionSeries DaysCharged = new("Days charged", "#8A97A2", 2, null);  // slate grey
        public static readonly InspectionSeries Reports = new("Reports issued", "#3F5364", 2, "5 3");   // KOR slate

        public static readonly InspectionSeries[] All = { Bookings, DaysCharged, Reports };

        private InspectionSeries(string name, string hex, int pdfStrokeWidth, string? pdfDash)
        {
            Name = name;
            Hex = hex;
            PdfStrokeWidth = pdfStrokeWidth;
            PdfDash = pdfDash;
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            Brush = brush;
        }

        public string Name { get; }

        /// <summary>The colour as #RRGGBB, for the PDF.</summary>
        public string Hex { get; }

        /// <summary>The same colour, frozen, for the window.</summary>
        public Brush Brush { get; }

        public int PdfStrokeWidth { get; }

        /// <summary>The PDF line's dash pattern; null for a solid line.</summary>
        public string? PdfDash { get; }
    }
}

#nullable enable
using System.Windows;

namespace Kor.Operations;

/// <summary>Features taken off the screen but kept whole: code, tables and MCP server. True = paused, so set one to
/// false and rebuild to bring that feature back. The visibilities below are for XAML and follow the switches.</summary>
public static class PausedFeatures
{
    /// <summary>Ian, 21 Dec 2026: "let's not worry about compensation or collections right now. We can come back ot that
    /// but i think pausing development on them and removing them from the interface is better right now".</summary>
    public static readonly bool Compensation = true;

    /// <summary>Ian, 21 Dec 2026, the same message. While paused no collections case is read from the MCP server and
    /// every receivable is shown together. The server's own /ask tools and AR alert are not affected.</summary>
    public static readonly bool Collections = true;

    public static Visibility CompensationVisibility => Compensation ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility CollectionsVisibility => Collections ? Visibility.Collapsed : Visibility.Visible;
}

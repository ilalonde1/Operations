#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace Kor.Operations.App.PMTools;

/// <summary>One meeting priority as every surface shows it: the label, the accent (row stripe, chips,
/// report chip, Excel cell), and the dropdown pill's darker text on a light background - a deliberate
/// variant of the same colour, kept here beside it so they are maintained together.</summary>
public sealed record PriorityStyle(int Value, string Label, string AccentHex, string TextHex, string BackgroundHex);

/// <summary>
/// D07 (row 2451): the ONE priority descriptor. The Priority dropdown (WorkloadMeetingWindow.xaml) is
/// generated from <see cref="Choices"/>; PmToolsViewModel.PriorityColorHex, the row and chip labels and
/// the report read <see cref="For"/>. Before, the dropdown hardcoded five labels and colour pairs
/// (its P1 #B91C1C beside the palette's #DC2626, as two unrelated lists), and the label was a switch
/// in WorkloadMeetingProjectRow and a "P{p}" in the report.
/// </summary>
public static class PriorityPalette
{
    /// <summary>The dropdown's items in SelectedIndex order: index 0 is "no priority", then P1-P5.</summary>
    public static IReadOnlyList<PriorityStyle> Choices { get; } = new[]
    {
        new PriorityStyle(0, "", "Transparent", "Transparent", "Transparent"),
        new PriorityStyle(1, "P1", "#DC2626", "#B91C1C", "#FEE2E2"),
        new PriorityStyle(2, "P2", "#EA580C", "#C2410C", "#FFEDD5"),
        new PriorityStyle(3, "P3", "#D97706", "#A16207", "#FEF9C3"),
        new PriorityStyle(4, "P4", "#2563EB", "#1D4ED8", "#DBEAFE"),
        new PriorityStyle(5, "P5", "#6B7280", "#475569", "#F1F5F9"),
    };

    /// <summary>P1-P5's style; null for no priority (0) or anything outside 1-5.</summary>
    public static PriorityStyle? For(int priority)
        => Kor.Operations.PMTools.PmToolsViewModel.IsPrioritised(priority) ? Choices[priority] : null;

    /// <summary>"P1".."P5"; empty for no priority.</summary>
    public static string Label(int priority) => For(priority)?.Label ?? "";
}

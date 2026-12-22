#nullable enable
using System.Windows;

namespace Kor.Operations;

internal sealed record HomeTileVisibilityState(
    Visibility Financials,
    Visibility Compensation,
    Visibility PmTools,
    Visibility StandardDetails,
    Visibility GeneralTools,
    Visibility FeeProposalBuilder,
    Visibility FileSyncCommandCenter,
    Visibility NetworkOps,
    Visibility MondayBriefing,
    Visibility CooCard,
    Visibility BdDirector,
    Visibility Opportunities,
    Visibility BusinessDevelopment,
    Visibility BdReports)
{
    /// <summary>The Compensation tile, from either route (the user's group, or the restricted fallback).</summary>
    internal static Visibility CompensationTile(bool allowed)
        => allowed && !PausedFeatures.Compensation ? Visibility.Visible : Visibility.Collapsed;

    internal static HomeTileVisibilityState ForSecurityLookupFailure() => new(
        Financials: Visibility.Collapsed,
        Compensation: Visibility.Collapsed,
        PmTools: Visibility.Visible,
        StandardDetails: Visibility.Visible,
        GeneralTools: Visibility.Visible,
        FeeProposalBuilder: Visibility.Visible,
        FileSyncCommandCenter: Visibility.Collapsed,
        NetworkOps: Visibility.Collapsed,
        MondayBriefing: Visibility.Collapsed,
        CooCard: Visibility.Collapsed,
        BdDirector: Visibility.Collapsed,
        Opportunities: Visibility.Collapsed,
        BusinessDevelopment: Visibility.Collapsed,
        BdReports: Visibility.Collapsed);
}

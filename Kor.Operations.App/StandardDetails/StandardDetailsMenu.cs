#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// Row 10370 (Ian 19 Dec: "consolidate the gatekeeper tasks and only have them visible for the gatekeeper"): which menu lines each
/// person sees. Tools is everyone's; the Gatekeeper button is shown only to those who may approve or reject, and its publisher section
/// only to those who may publish. The rights are the same ones each handler asks for (StandardDetailsAccessPolicy), so nobody is offered
/// what they would be refused. "-" is a separator. The window's own menus are built in StandardDetailsWindow.xaml and a UI test reads
/// them against these lists, so the two cannot drift apart unseen.
/// </summary>
internal static class StandardDetailsMenu
{
    internal const string Separator = "-";

    /// <summary>The Tools menu: the same for every role.</summary>
    internal static IReadOnlyList<string> Tools { get; } = new[]
    {
        "Compose Sheet", Separator, "Add KOR details to my Bluebeam", Separator, "Propose a detail", "My proposals",
    };

    /// <summary>The Gatekeeper menu's lines for an approver (no publisher section).</summary>
    internal static IReadOnlyList<string> GatekeeperForApprovers { get; } = new[]
    {
        "Proposals", Separator, "Edit title / discipline", "Retire detail", Separator, "Reconcile with the model", Separator, "Registers and catalogue history",
    };

    /// <summary>The publisher-only section at the foot of the Gatekeeper menu (Ian 19 Dec 21:4x: Publish to Master and Save layout from Master only).</summary>
    internal static IReadOnlyList<string> PublisherSection { get; } = new[]
    {
        Separator, "Publish to Master", "Save layout from Master",
    };

    /// <summary>Whether this person sees the Gatekeeper button at all: an approver, publisher or admin.</summary>
    internal static bool ShowsGatekeeper(bool mayApprove, bool mayPublish) => mayApprove || mayPublish;

    /// <summary>Whether this person sees the publisher section inside the Gatekeeper menu.</summary>
    internal static bool ShowsPublisherSection(bool mayPublish) => mayPublish;

    /// <summary>The Gatekeeper menu's lines this person sees; empty when the button is not shown.</summary>
    internal static IReadOnlyList<string> Gatekeeper(bool mayApprove, bool mayPublish)
        => !ShowsGatekeeper(mayApprove, mayPublish) ? System.Array.Empty<string>()
            : ShowsPublisherSection(mayPublish) ? GatekeeperForApprovers.Concat(PublisherSection).ToArray()
            : GatekeeperForApprovers;

    /// <summary>The rights read from the policy (null = no policy yet: nothing beyond Tools).</summary>
    internal static (bool MayApprove, bool MayPublish) Rights(StandardDetailsAccessPolicy? policy)
        => (policy?.CanApproveOrReject() == true, policy?.CanPublish() == true);
}

#nullable enable
using System;
using Kor.Operations.App.Options;
using Kor.Operations.App.Services;
using Kor.Operations.Services;

namespace Kor.Operations.PMTools;

/// <summary>Who may see staff grades: the members of SecurityGroup.StaffGrades.Members in App.config (Ian 24 Dec 2026, #161023), apart from
/// who may open Financials. A user not named there, or a list that is missing, sees none.</summary>
internal static class StaffGradesAccess
{
    internal static bool Has(string? user) => SecurityGroupAccess.IsUserInGroup(KnownRoles.StaffGrades, user);

    internal static bool CurrentUserHas()
    {
        var named = AppServices.GetOptional<UserOptions>()?.UserUpnOverride;
        return Has(string.IsNullOrWhiteSpace(named) ? $"{Environment.UserName}@korstructural.com" : named.Trim());
    }
}

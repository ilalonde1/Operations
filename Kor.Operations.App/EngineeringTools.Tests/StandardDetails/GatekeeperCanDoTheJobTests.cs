using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The person who runs the standard-details catalogue has to be in the groups that unlock the job, and the people who only
/// use it must not be.
///
/// WHY THIS IS CHECKED. Every governed control in the module is hidden or disabled by
/// StandardDetailsAccessPolicy, and a missing membership does not fail — it just renders an app with
/// the buttons gone. Lindsay was handed the gatekeeper role while being in NONE of the five groups,
/// which would have looked exactly like the feature not existing.
///
/// WHAT IT COVERS: that the App.config that ships gives each person the role Ian named on 16 Dec 2026 ("Nelson and Lindsay
/// as Gatekeepers who make the changes in Revit. Griffin and Jim who are Engineers"): all four, and Ian, see the module; the
/// gatekeepers are in Approvers and Publishers; the engineers, and Rory and Serban with them, are in Contributors (saving a
/// job's set) and in none of Approvers, Publishers, Admins; and Approvers and Publishers each hold exactly Ian, Nelson,
/// Lindsay and administrator. Matched the same way SecurityGroupAccess matches — full identity or the part before the '@',
/// case-insensitive, separators ; , tab or newline, "*" for everyone.
/// WHAT IT DOES NOT COVER: whether the address is the one Windows resolves for each person at runtime (that
/// comes from Environment.UserName or a UPN override on their machine, not from here); who else is in Members or
/// Contributors; whether each button asks StandardDetailsAccessPolicy at all; whether a gatekeeper may write
/// the MASTER's folder on the file server, or reach StandardDetails.BridgeRoot (both are outside the repo); and anything
/// about the KorStandards SQL logins, which are a separate gate entirely — being in these groups does not grant a single
/// database permission.
///
/// A same-class fault it would NOT catch: the group key itself being renamed in both App.config and
/// KnownRoles at once, which would leave this passing while every real user silently lost access.
/// </summary>
public sealed class GatekeeperCanDoTheJobTests
{
    /// <summary>The gatekeepers (Ian 16 Dec 2026), and Ian. Approvers is asserted in its own right, though a publisher may
    /// approve anyway, so taking someone out of Publishers later does not quietly take approving away too.</summary>
    [Theory]
    [InlineData("ilalonde@korstructural.com")]
    [InlineData("nyu@korstructural.com")]
    [InlineData("lfinnigan@korstructural.com")]
    public void A_gatekeeper_sees_the_module_approves_and_publishes(string person)
    {
        foreach (var group in new[] { "StandardDetails", "StandardDetailsApprovers", "StandardDetailsPublishers" })
        {
            Assert.True(IsIn(group, person),
                $"{person} is not in SecurityGroup.{group}.Members, so the Standard Details buttons that group unlocks will "
                + $"simply be absent. Present: {string.Join(", ", MembersOf(group))}");
        }
    }

    /// <summary>
    /// The engineers (Ian 16 Dec 2026; this replaces his 8 Dec "initially" of #151126, when both were publishers). They open
    /// the module and save a job's set. Add detail, Edit, Retire, Approve and Reject ask for an approver or higher; Publish to
    /// Master, Save layout and the "Office standard sheets" box ask for a publisher or higher. So being in none of Approvers,
    /// Publishers and Admins is what keeps the office catalogue out of their hands. Serban and Rory have the same access, also
    /// on Ian's word of 16 Dec 2026: "Rory and Serban no longer approve" (#156867), and both keep saving a job's set.
    /// </summary>
    [Theory]
    [InlineData("gdow@korstructural.com")]
    [InlineData("jdesroches@korstructural.com")]
    [InlineData("sacosti@korstructural.com")]
    [InlineData("rbeirne@korstructural.com")]
    public void An_engineer_saves_job_sets_and_cannot_change_the_office_catalogue(string person)
    {
        Assert.True(IsIn("StandardDetails", person), $"{person} does not see the Standard Details tile.");
        Assert.True(IsIn("StandardDetailsContributors", person), $"{person} is not in StandardDetailsContributors, so cannot save a job's set.");
        foreach (var group in new[] { "StandardDetailsApprovers", "StandardDetailsPublishers", "StandardDetailsAdmins" })
        {
            Assert.False(IsIn(group, person), $"{person} is in SecurityGroup.{group}.Members, which lets an engineer change the office catalogue.");
        }
    }

    /// <summary>What a contributor who is no publisher gets in Compose Sheet: job sets yes, the office sheets no.</summary>
    [Fact]
    public void A_contributor_may_save_a_job_set_and_never_an_office_set()
    {
        Assert.Null(ProjectSetAccess.Refusal(ProjectSetAccess.JobOwner, canContribute: true, canPublish: false));
        Assert.NotNull(ProjectSetAccess.Refusal(ProjectSetAccess.OfficeOwner, canContribute: true, canPublish: false));
        Assert.False(ProjectSetAccess.CanSeeOfficeSets(canPublish: false));
    }

    /// <summary>The whole Publishers list, so a name added later has to be put here too, on Ian's word.</summary>
    [Fact]
    public void Only_Ian_the_gatekeepers_and_administrator_publish()
        => AssertHoldsOnlyIanTheGatekeepersAndAdministrator("StandardDetailsPublishers");

    /// <summary>The whole Approvers list, the same way (Ian 16 Dec 2026, #156867: "Rory and Serban no longer approve").</summary>
    [Fact]
    public void Only_Ian_the_gatekeepers_and_administrator_approve()
        => AssertHoldsOnlyIanTheGatekeepersAndAdministrator("StandardDetailsApprovers");

    private static void AssertHoldsOnlyIanTheGatekeepersAndAdministrator(string group)
    {
        var people = MembersOf(group)
            .Select(LocalPart)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);

        Assert.Equal(new[] { "administrator", "ilalonde", "lfinnigan", "nyu" }, people);
    }

    private static bool IsIn(string group, string person)
        => MembersOf(group).Any(x => x == "*"
                                  || string.Equals(x, person, StringComparison.OrdinalIgnoreCase)
                                  || string.Equals(x, LocalPart(person), StringComparison.OrdinalIgnoreCase));

    private static string LocalPart(string identity) => identity.Split('@')[0];

    private static string[] MembersOf(string group)
    {
        var key = $"SecurityGroup.{group}.Members";
        var config = XDocument.Load(Path.Combine(AppRoot(), "App.config"));
        var raw = config.Descendants("add")
            .FirstOrDefault(x => string.Equals((string?)x.Attribute("key"), key, StringComparison.OrdinalIgnoreCase))
            ?.Attribute("value")?.Value;

        Assert.False(string.IsNullOrWhiteSpace(raw), $"{key} is missing or empty in App.config.");
        return raw!.Split(new[] { ';', ',', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .ToArray();
    }

    /// <summary>Anchored on the csproj, not a folder name — see ButtonHeightFitsItsTemplateTests.</summary>
    private static string AppRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kor.Operations.App.csproj")))
        {
            dir = dir.Parent;
        }

        Assert.True(dir is not null, "Could not locate Kor.Operations.App.csproj from the test output directory.");
        return dir!.FullName;
    }
}

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The person who runs the standard-details catalogue has to be in the groups that unlock the job.
///
/// WHY THIS IS CHECKED. Every governed control in the module is hidden or disabled by
/// StandardDetailsAccessPolicy, and a missing membership does not fail — it just renders an app with
/// the buttons gone. Lindsay was handed the gatekeeper role while being in NONE of the five groups,
/// which would have looked exactly like the feature not existing.
///
/// WHAT IT COVERS: that the App.config that ships actually lists the gatekeeper in the two groups her
/// role needs today (StandardDetails, StandardDetailsApprovers), and each of the five publishers (Ian 8 Dec,
/// #151126: Ian, Griffin Dow, Jim DesRoches, Nelson Yu, Lindsay Finnigan) in StandardDetailsPublishers AND in
/// StandardDetails (without which the tile is hidden and publishing is unreachable), matched the same way
/// SecurityGroupAccess matches — full identity or the part before the '@', case-insensitive, separators ; , tab
/// or newline. Publisher membership also grants approve, reject and contribute (StandardDetailsAccessPolicy).
/// WHAT IT DOES NOT COVER: whether the address is the one Windows resolves for each person at runtime (that
/// comes from Environment.UserName or a UPN override on their machine, not from here); whether anyone
/// outside these six names should or should not be in a group; whether StandardDetails.BridgeRoot is reachable
/// by them (the 302N share's access is outside the repo); and anything about the KorStandards SQL logins, which
/// are a separate gate entirely — being in these groups does not grant a single database permission.
///
/// A same-class fault it would NOT catch: the group key itself being renamed in both App.config and
/// KnownRoles at once, which would leave this passing while every real user silently lost access.
/// </summary>
public sealed class GatekeeperCanDoTheJobTests
{
    private const string Gatekeeper = "lfinnigan@korstructural.com";

    [Theory]
    // Seeing the module at all, then the one that unlocks her verbs.
    [InlineData("StandardDetails")]
    // Approve/reject, and from migration 102: Add detail, Edit, Retire. Also satisfies CanContribute.
    [InlineData("StandardDetailsApprovers")]
    // Publishers is checked for her, with the other four publishers, by the case below (Ian 8 Dec, #151126: all five are
    // publishers initially; this supersedes 89eb4983's Ian + administrator and his 9 Nov "as is").
    public void The_gatekeeper_is_in_the_group_that_unlocks_her_job(string group)
    {
        var members = MembersOf($"SecurityGroup.{group}.Members");

        Assert.True(members.Length > 0, $"SecurityGroup.{group}.Members is missing or empty in App.config.");

        // SecurityGroupAccess accepts the full identity or the local part, so accept either here.
        var local = Gatekeeper[..Gatekeeper.IndexOf('@')];
        var found = members.Any(x =>
            string.Equals(x, Gatekeeper, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(x, local, StringComparison.OrdinalIgnoreCase));

        Assert.True(found,
            $"{Gatekeeper} is not in SecurityGroup.{group}.Members, so the Standard Details buttons that "
            + $"group unlocks will simply be absent for her. Present: {string.Join(", ", members)}");
    }

    /// <summary>
    /// The five publishers (Ian 8 Dec, #151126): each is in StandardDetailsPublishers, and each is in StandardDetails so
    /// the module's tile shows at all. Ian stays among them, as the 9 Nov case asserted. A publisher can also approve,
    /// reject and contribute (StandardDetailsAccessPolicy), so this list is also who can do those.
    /// </summary>
    [Theory]
    [InlineData("ilalonde@korstructural.com")]
    [InlineData("gdow@korstructural.com")]
    [InlineData("jdesroches@korstructural.com")]
    [InlineData("nyu@korstructural.com")]
    [InlineData("lfinnigan@korstructural.com")]
    public void Each_of_the_five_publishers_sees_the_module_and_can_publish(string publisher)
    {
        var local = publisher[..publisher.IndexOf('@')];
        foreach (var group in new[] { "StandardDetailsPublishers", "StandardDetails" })
        {
            var members = MembersOf($"SecurityGroup.{group}.Members");
            Assert.True(members.Any(x => string.Equals(x, publisher, StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(x, local, StringComparison.OrdinalIgnoreCase)),
                $"{publisher} is not in SecurityGroup.{group}.Members. Present: {string.Join(", ", members)}");
        }
    }

    private static string[] MembersOf(string key)
    {
        var config = XDocument.Load(Path.Combine(AppRoot(), "App.config"));
        var raw = config.Descendants("add")
            .FirstOrDefault(x => string.Equals((string?)x.Attribute("key"), key, StringComparison.OrdinalIgnoreCase))
            ?.Attribute("value")?.Value;

        return string.IsNullOrWhiteSpace(raw)
            ? Array.Empty<string>()
            : raw.Split(new[] { ';', ',', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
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

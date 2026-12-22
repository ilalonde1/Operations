using Kor.Operations.Mcp.Tools;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.Mcp.Tests.Tools;

/// <summary>D29 in /ask (row 10464): a person's approved earlier Deltek ID counts there as it does in the app.
/// COVERS: where the list is read from, and what is said when it cannot be. DOES NOT COVER: the folding itself (the app's D29
/// tests) or the server login's rights (migration 016, read back live). A same-class fault it would NOT catch: another tool
/// that loads employee hours without the list.</summary>
public sealed class EmployeeIdentityLinksInAskTests
{
    [Fact]
    public void TheList_IsReadFromKorTransmittals_WithTheServersOwnLogin()
    {
        var cs = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            EmployeePerformanceTool.KorTransmittalsConnection("Server=S\\X;Database=KorMcp;User Id=u;Password=p"));
        Assert.Equal(("KorTransmittals", "S\\X", "u"), (cs.InitialCatalog, cs.DataSource, cs.UserID));
        Assert.Equal("", EmployeePerformanceTool.KorTransmittalsConnection(""));
    }

    [Fact]
    public async Task AnUnreadableList_IsSaid_NeverSilentlyEmpty()
    {
        var none = await EmployeeIdentityLinkStore.LoadOrExplainAsync("", _ => { }, CancellationToken.None);
        Assert.Empty(none.Links);
        Assert.Contains("cannot be read", none.Status);

        Exception? seen = null;
        var bad = await EmployeeIdentityLinkStore.LoadOrExplainAsync("not a connection string", ex => seen = ex, CancellationToken.None);
        Assert.NotNull(seen);
        Assert.True(bad.ListUnread);
        Assert.Contains("could not be read", bad.Status);
        Assert.DoesNotContain("saved", bad.Status);   // get_employee_performance returns this text and saves nothing
    }
}

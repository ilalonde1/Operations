#nullable enable
using System;
using System.Linq;
using System.Threading;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Adversarial round 1, 22: the 30 prioritised jobs the reviewer saw as a bare number with no PM on 21 Dec 2026 (off the hot
/// list, or closed), read from LIVE Deltek, read-only, by the query the Workload Meeting now uses. COVERS: each gets a name and
/// a PM; a number Deltek does not hold is left out. DOES NOT COVER: the window that asks. A same-class fault it would NOT catch:
/// a name that is not the one the project rows show.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class MeetingJobNamesLiveTests(ITestOutputHelper output)
{
    private static readonly string[] SeenWithoutAName =
    {
        "01820-01", "01826-01", "30101-12", "30838-01", "31053-01", "31056-01", "31057-03", "31065-01", "31085-01", "31093-01",
        "31098-01", "31132-01", "31138-01", "31150-01", "31157-01", "31162-01", "31168-01", "31168-02", "31168-03", "31171-01",
        "31194-01", "31222-01", "31224-01", "31229-01", "40113-01", "40117-01", "50054-01", "70064-01", "70065-01", "80056-09",
    };

    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task EveryJobSeenWithoutAName_HasOneInDeltek()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var svc = new FinancialsService(sp.GetRequiredService<DeltekOdbcOptions>(), new FinancialsOptions());
        var names = await svc.GetJobNamesAsync(SeenWithoutAName.Append("39999-99").ToArray(), CancellationToken.None);
        foreach (var w in SeenWithoutAName)
            output.WriteLine(names.TryGetValue(w, out var n) ? $"{w}|{n.Name}|{n.Pm}|{n.DraftingManager}" : $"{w}|NOT IN DELTEK");
        var bare = SeenWithoutAName.Where(w => !names.TryGetValue(w, out var n) || n.Name.Length == 0 || n.Pm.Length == 0).ToList();
        Assert.True(bare.Count == 0, $"{bare.Count} of {SeenWithoutAName.Length} still have no name or no PM: {string.Join(", ", bare)}");
        Assert.False(names.ContainsKey("39999-99"));
    }
}

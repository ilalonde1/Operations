#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>A connection string by name from the SOURCE tree's Kor.Operations.App App.config (found by walking up from the test
/// output to Kor.Operations.App.csproj): what the gated live tests that read or write KorStandards use. Shared so the lookup is
/// written once (review 6164); nine older copies elsewhere in this folder still carry their own private Conn (21 Dec, a content search for
/// Descendants("connectionStrings") over this test project: 12 files before this change).</summary>
internal static class SourceAppConfig
{
    internal static string ConnectionString(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kor.Operations.App.csproj"))) dir = dir.Parent;
        Assert.True(dir is not null, "Could not locate Kor.Operations.App.csproj from the test output directory.");
        return XDocument.Load(Path.Combine(dir!.FullName, "App.config")).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == name).Attribute("connectionString")!.Value;
    }
}

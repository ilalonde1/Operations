#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.Mcp.Ai;
using Kor.Operations.Mcp.Audit;
using Kor.Operations.Mcp.Options;
using Kor.Operations.Mcp.Tools;
using Kor.Operations.Tests.Financials.Executive;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;
using Xunit;
using AppFin = Kor.Operations.Financials;

namespace Kor.Operations.Tests.Financials;

/// <summary>
/// Finding 3, adversarial round 1 (row 10464): KOR has no "WIP / earned but unbilled / overbilled" figure, so nothing gives one.
/// COVERS, offline: get_wip's answer (no amount, no Deltek service behind it, names get_backlog and get_ar); every /ask tool
/// description and /ask prompt line that speaks of WIP, earned or overbilled denies the figure; no type or member named Wip in
/// the Financials, PM Tools, morning brief and MCP code but the tool itself; no dictionary entry or Executive Summary tile for
/// it; and, in the source, no read of PRSummaryMain.Unbilled and no Revenue less Billed.
/// DOES NOT COVER: the bare words Unbilled and Overbilled (total fee less invoices is right and stays: Total Unbilled, the
/// "Billed past the original fee" badge, the brief's unbilled fee per PM); documents; what the model answers live.
/// A same-class fault it would NOT catch: the figure built under a new name from two reads that are subtracted in variables
/// not called Revenue and Billed.
/// </summary>
public sealed class NoEarnedButUnbilledFigureTests
{
    private static readonly Regex Speaks = new(@"\bWIP\b|\bearned\b|\boverbilled\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Denies = new(@"\bno (WIP|earned)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Fact]
    public async Task GetWip_ReturnsNoAmount_ReadsNothing_AndNamesTheToolsThatAnswer()
    {
        var ctor = Assert.Single(typeof(WipTool).GetConstructors());
        Assert.DoesNotContain(ctor.GetParameters(), p => p.ParameterType.Namespace?.StartsWith("Kor.Operations.Financials", StringComparison.Ordinal) == true);
        var audit = new AuditLogger(Microsoft.Extensions.Options.Options.Create(new McpOptions()), NullLogger<AuditLogger>.Instance);
        var tool = (WipTool)Activator.CreateInstance(typeof(WipTool), audit)!;

        using var json = JsonDocument.Parse(await tool.GetWipAsync(CancellationToken.None));

        var numbers = json.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number).Select(p => p.Name);
        Assert.Equal(new[] { "durationMs" }, numbers);
        var text = string.Join(" ", json.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).Select(p => p.Value.GetString()));
        Assert.All(json.RootElement.EnumerateObject(), p => Assert.Contains(p.Value.ValueKind, new[] { JsonValueKind.String, JsonValueKind.Number }));
        Assert.DoesNotMatch(@"\d", text);
        Assert.Matches(Denies, text);
        Assert.Contains("get_backlog", text, StringComparison.Ordinal);
        Assert.Contains("get_ar", text, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryToolDescription_ThatSpeaksOfIt_DeniesIt()
    {
        var tools = typeof(WipTool).Assembly.GetTypes().SelectMany(t => t.GetMethods())
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() != null)
            .Select(m => (m.GetCustomAttribute<McpServerToolAttribute>()!.Name, Text: m.GetCustomAttribute<DescriptionAttribute>()?.Description ?? "")).ToList();
        Assert.Contains(tools, t => t.Name == "get_wip" && Denies.IsMatch(t.Text));
        var offers = tools.Where(t => Speaks.IsMatch(t.Text) && !Denies.IsMatch(t.Text)).Select(t => t.Name).ToList();
        Assert.True(offers.Count == 0, $"{offers.Count} of {tools.Count} tool descriptions offer an earned figure: {string.Join(", ", offers)}");
    }

    [Fact]
    public void EveryPromptLine_ThatSpeaksOfIt_DeniesIt()
    {
        var prompt = (string)typeof(AskService).GetField("SystemPrompt", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;
        var lines = prompt.Split('\n').Select(l => l.Trim()).ToList();
        var offers = lines.Where(l => (Speaks.IsMatch(l) || l.Contains("get_wip", StringComparison.Ordinal)) && !Denies.IsMatch(l)).ToList();
        Assert.True(offers.Count == 0, $"{offers.Count} prompt lines offer an earned figure:\n" + string.Join("\n", offers));
        Assert.Equal(2, lines.Count(l => l.Contains("get_wip", StringComparison.Ordinal)));
        Assert.Matches(@"(?s)PRSummaryMain — .*?Unbilled is never .*?work in progress.*?tkDetail", prompt);
    }

    [Fact]
    public void NoTypeOrMember_IsNamedWip()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var wip = new Regex("(?:^|[a-z_<])Wip(?![a-z])", RegexOptions.CultureInvariant);
        var scopes = new[] { "Kor.Operations.Financials", "Kor.Operations.PMTools", "Kor.Operations.Mcp", "Kor.MorningBrief" };
        var assemblies = new[] { typeof(AppFin.ExecutiveKpi), typeof(AppFin.BacklogService), typeof(WipTool), typeof(MorningBrief.MorningFacts) }.Select(t => t.Assembly).Distinct();
        var types = assemblies.SelectMany(a => a.GetTypes())
            .Where(t => t.Assembly == typeof(MorningBrief.MorningFacts).Assembly || scopes.Any(s => t.Namespace?.StartsWith(s, StringComparison.Ordinal) == true)).ToList();
        Assert.True(types.Count > 200, $"only {types.Count} types scanned");
        var named = types.Where(t => t != typeof(WipTool) && t.DeclaringType != typeof(WipTool))
            .SelectMany(t => t.GetMembers(all).Select(m => m.Name).Append(t.Name).Where(n => wip.IsMatch(n)).Select(n => $"{t.Name}.{n}")).Distinct().ToList();
        Assert.True(named.Count == 0, $"{named.Count} types or members named Wip:\n" + string.Join("\n", named));
    }

    [Fact]
    public void NoDictionaryEntry_AndNoTile_OffersIt()
    {
        var offer = new Regex(@"\bWIP\b|unbilled earned|earned.{0,5}(not|but).{0,5}(yet.)?(invoiced|billed)|\boverbilled\b|Revenue - Billed", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var entries = AppFin.FinancialMetricDefinitions.Definitions.Where(d => offer.IsMatch($"{d.Key} {d.Value.DisplayName} {d.Value.Description} {d.Value.Formula}")).Select(d => d.Key).ToList();
        Assert.True(entries.Count == 0, "dictionary entries that offer it: " + string.Join(", ", entries));

        var result = ExecutiveSummaryTestSupport.Build(deltek: SyntheticDeltekData.Default());
        Assert.NotEmpty(result.Kpis);
        Assert.DoesNotContain(result.Kpis, k => offer.IsMatch($"{k.Title} {k.SubText} {k.InlineSubText}"));
        Assert.DoesNotContain(result.Trends, t => offer.IsMatch(t.Title));
    }

    [Fact]
    public void NoSource_ReadsDelteksUnbilledColumn_OrSubtractsBilledFromRevenue()
    {
        var root = Kor.Operations.App.Tests.XamlStaticResourceOrderTests.GetRepoRoot();
        var sep = Path.DirectorySeparatorChar;
        var sql = new Regex("\"(?:[^\"]|\"\")*dbo\\.PRSummaryMain(?:[^\"]|\"\")*\"", RegexOptions.CultureInvariant);
        var schema = new Regex("\"PRSummaryMain\",\\s*\"Unbilled\"", RegexOptions.CultureInvariant);
        var gap = new Regex(@"\b\w*(Revenue|Earned)\w*(,\s*0)?\)*\s*-\s*[\w.(]*Billed\b", RegexOptions.CultureInvariant);
        var scanned = 0;
        var reads = 0;
        var bad = new List<string>();
        foreach (var folder in new[] { "Kor.Operations.App/Financials", "Kor.Operations.App/PMTools", "Kor.Operations.Business", "Kor.Operations.Mcp", "Kor.Operations.Mcp.Smoke", "tools/MorningBrief" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{sep}obj{sep}", StringComparison.Ordinal) || file.Contains($"{sep}bin{sep}", StringComparison.Ordinal)) continue;
                scanned++;
                var text = File.ReadAllText(file);
                var queries = sql.Matches(text);
                reads += queries.Count;
                if (queries.Any(q => Regex.IsMatch(q.Value, @"\bUnbilled\b")) || schema.IsMatch(text)) bad.Add(Path.GetFileName(file) + ": reads PRSummaryMain.Unbilled");
                bad.AddRange(gap.Matches(text).Select(m => $"{Path.GetFileName(file)}: {m.Value}"));
            }
        Assert.True(scanned > 100 && reads >= 5, $"scanned {scanned} files and {reads} PRSummaryMain queries; the scan reads the wrong text");
        Assert.True(bad.Count == 0, $"{bad.Count} places build the figure:\n" + string.Join("\n", bad));
    }
}

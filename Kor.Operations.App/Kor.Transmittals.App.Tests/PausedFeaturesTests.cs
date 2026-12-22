#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Kor.Operations.App.Tests.Financials;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Financials;
using Kor.Operations.Services;
using Xunit;

namespace Kor.Operations.App.Tests;

/// <summary>
/// Ian, 21 Dec 2026: Compensation and Collections are paused and off the interface (<see cref="PausedFeatures"/>).
/// Every expectation follows its switch. COMPARES: both routes that show the Compensation tile, the Analytics text that
/// names Compensation, whether a collections case is asked for, and that the receivables shown are then the whole; with
/// <see cref="PausedFeaturesWindowTests"/>, the words and tooltips of the real Financials window. DOES NOT COMPARE:
/// live figures, or text the MCP server writes (Monday Briefing, COO Card, /ask). A same-class fault it would NOT catch: a new
/// window, outside Financials and Home, that opens either feature.
/// </summary>
public sealed class PausedFeaturesTests
{
    [Fact]
    public void Compensation_TheHomeTile_IsHiddenOnBothRoutes()
    {
        Assert.Equal(PausedFeatures.CompensationVisibility, HomeTileVisibilityState.CompensationTile(allowed: true));
        Assert.Equal(Visibility.Collapsed, HomeTileVisibilityState.CompensationTile(allowed: false));

        var code = Read("HomeWindow.xaml.cs");
        var sets = Regex.Matches(code, @"CompensationTileHost\.Visibility\s*=\s*([^;]+);");
        Assert.Equal(2, sets.Count);
        Assert.All(sets, m => Assert.StartsWith("HomeTileVisibilityState.CompensationTile(", m.Groups[1].Value, StringComparison.Ordinal));
        // Before either route has run, the tile has the switch's value.
        Assert.Matches(@"x:Name=""CompensationTileHost""\s+Visibility=""\{x:Static \w+:PausedFeatures\.CompensationVisibility\}""", Read("HomeWindow.xaml"));
    }

    [Fact]
    public void Compensation_IsNotNamed_WhenAnalyticsCannotSaveTheGrades()
    {
        var text = Kor.Operations.PMTools.HistoricalAnalyticsViewModel.GradesNotSavedText("no connection");
        Assert.Contains("no connection", text, StringComparison.Ordinal);
        Assert.Equal(!PausedFeatures.Compensation, text.Contains("Compensation", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Collections_NoCaseIsAskedFor_AndTheSplitIsAKnownNone()
    {
        var asked = 0;
        var set = new HashSet<(string, string)> { ("31000", "INV-1") };
        var (found, unknown) = await ExecutiveSummaryService.CollectionsSplitAsync(
            _ => { asked++; return Task.FromResult<IReadOnlySet<(string Wbs1, string Invoice)>?>(set); }, CancellationToken.None);
        Assert.Null(unknown);
        Assert.Equal(PausedFeatures.Collections ? (0, 0) : (1, 1), (asked, found!.Count));

        // No server configured is no longer "unknown" either.
        var (_, whenMissing) = await ExecutiveSummaryService.CollectionsSplitAsync(null, CancellationToken.None);
        Assert.Equal(PausedFeatures.Collections, whenMissing is null);

        // Both services ask through this one method.
        foreach (var file in new[] { "ExecutiveSummaryService.cs", "FinancialsService.cs" })
            Assert.Single(Regex.Matches(Read("Financials", file), @"CollectionsSplitAsync\(_activeCollectionsProvider"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Collections_TheReceivablesWords_NameTheSplit_OnlyWhenThereIsOne(bool paused)
    {
        var words = new[]
        {
            ArWording.HeadlineLabelWhen(paused), ArWording.HeadlineTipWhen(paused), ArWording.ColumnHeaderWhen(paused),
            ArWording.ClientColumnTipWhen(paused), ArWording.ClientLabelWhen(paused), ArWording.ClientTipWhen(paused),
            ArWording.AgedLabelWhen(paused), ArWording.AgedTipWhen(paused), ArWording.ProjectColumnTipWhen(paused),
        };
        Assert.All(words, w => Assert.Equal(!paused, PausedFeaturesWindowTests.Split.IsMatch(w)));
    }

    [Fact]
    public void Collections_NoKpiDictionaryEntry_NamesTheSplit()
    {
        var files = Directory.GetFiles(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Financials", "MetricDefinitions"), "*.cs");
        Assert.True(files.Length > 5);
        Assert.All(files, f => Assert.DoesNotMatch(PausedFeaturesWindowTests.Split, File.ReadAllText(f)));
    }

    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App" }.Concat(parts).ToArray()));
}

/// <summary>The real Financials window on fixture rows that DO hold a split: what is on each of its pages, grid headers and
/// tooltips included. Slow only because it draws; it reads nothing live. See <see cref="PausedFeaturesTests"/>.</summary>
[Trait("Speed", "Slow")]
public sealed class PausedFeaturesWindowTests
{
    internal static readonly Regex Split = new(@"collections (case|window|workspace)|in[ -]collections|^collections|active ar\b|regular ar\b|ar \(active\)", RegexOptions.IgnoreCase);

    [Fact]
    public void Collections_IsNowhereInTheFinancialsWindow() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var dir = Directory.CreateTempSubdirectory("kor-paused-").FullName;
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        FinancialsWindowRenderTests.Fill(vm);
        var client = vm.ClientRows[0];
        client.OutstandingInCollections = 4_000;
        client.Outstanding90PlusInCollections = 1_000;
        client.Projects.Add(new ClientProjectRow { Wbs1 = "31001-01", Outstanding = 40_000, OutstandingInCollections = 4_000 });
        vm.SelectedClient = client;
        var window = new FinancialsWindow(vm);
        var hits = new List<string>();
        var read = 0;
        for (var section = 0; section <= 5; section++)
        {
            vm.SectionIndex = section;
            InspectionsWindowRenderTests.Render(window, new Size(1650, 1100), Path.Combine(dir, $"{section}.png"));
            foreach (var t in Words((DependencyObject)window.Content, new HashSet<DependencyObject>()))
            {
                read++;
                if (Split.IsMatch(t.Trim())) hits.Add($"page {section}: {t.Trim()}");
            }
        }
        Assert.True(read > 200, $"only {read} texts were read, so this proves nothing");
        if (PausedFeatures.Collections) Assert.True(hits.Count == 0, $"{hits.Distinct().Count()} still on screen:\n" + string.Join("\n", hits.Distinct()));
        else Assert.NotEmpty(hits);
    });

    /// <summary>Every text, tooltip, accessible name and visible column header under an element that is not hidden.</summary>
    private static IEnumerable<string> Words(DependencyObject d, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(d) || d is UIElement { Visibility: not Visibility.Visible }) yield break;
        if (d is TextBlock tb) yield return tb.Text.Length > 0 ? tb.Text : new TextRange(tb.ContentStart, tb.ContentEnd).Text;
        if (d is ContentControl { Content: string s }) yield return s;
        if (d is FrameworkElement { ToolTip: { } tip }) yield return TipText(tip);
        if (AutomationProperties.GetName(d) is { Length: > 0 } name) yield return name;
        if (d is DataGrid grid)
        {
            foreach (var c in grid.Columns.Where(c => c.Visibility == Visibility.Visible))
            {
                if (c.Header is string h) yield return h;
                if (ToolTipService.GetToolTip(c) is { } ct) yield return TipText(ct);
                foreach (var set in c.HeaderStyle?.Setters.OfType<Setter>().Where(x => x.Property == FrameworkElement.ToolTipProperty) ?? [])
                    yield return TipText(set.Value);
            }
        }
        var children = LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>().ToList();
        if (d is Visual) for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) children.Add(VisualTreeHelper.GetChild(d, i));
        foreach (var child in children)
            foreach (var w in Words(child, seen)) yield return w;
    }

    private static string TipText(object? tip) => tip switch
    {
        string s => s,
        ToolTip t => TipText(t.Content),
        TextBlock b => b.Text,
        _ => tip?.ToString() ?? "",
    };
}

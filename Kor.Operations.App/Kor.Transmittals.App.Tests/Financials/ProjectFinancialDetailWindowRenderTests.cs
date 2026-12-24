#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 2454: renders the Financials project detail page to PNGs a person opens and LOOKS at
/// (%TEMP%\kor-financials-detail-screens), and reads back the Summary row's "Inspections Included" and
/// "Inspections Left" as the window shows them: a fixture with a number (over), one Unlimited, one Not set, and one whose
/// allowance read failed ("could not be read", not Not set).
///
/// With KOR_FINANCIALS_RENDER_LIVE=1 it ALSO loads 30996-01 and 31184-01 through FinancialsService's own
/// inspection load (LoadInspectionCountsSync: the days charged and, beside them, the allowance), with the Deltek
/// factory from FinancialsModule's registration on the built app's config, renders each and prints Included /
/// Total / Last Month / Left as the page shows them. The rest of the row (fee, hours) is not loaded: those figures
/// read 0 in the live renders.
///
/// WHAT IT COVERS: the window constructs on its real view model; the two new figures bind and show the rule's text;
/// both lie inside the window at its default width (the Summary row used to run off the right edge; proven to fail
/// on the old horizontal StackPanel); the page lays out non-blank. WHAT IT DOES NOT COVER: whether it looks GOOD (open the PNGs); the fee-breakdown
/// and team loads (they need AppServices); the full Financials load. A same-class fault it would NOT catch: another
/// Summary figure (not these two) clipped, or clipping at a width other than the window's default.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class ProjectFinancialDetailWindowRenderTests
{
    [Fact]
    public void Detail_page_shows_inspections_included_and_left()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kor-financials-detail-screens");
        Directory.CreateDirectory(dir);
        var live = Environment.GetEnvironmentVariable("KOR_FINANCIALS_RENDER_LIVE") == "1";
        var liveRows = live ? LiveRows("30996-01", "31184-01") : new List<FinancialsProjectRow>();
        Exception? failure = null;
        var written = 0;

        var thread = new Thread(() =>
        {
            try
            {
                // The page asks App.xaml's own resources (UnpostedBillingCellStyle) as well as the theme. A plain
                // Application (an OperationsApp runs its OnStartup on the first dispatcher pump and shuts down),
                // given App.xaml's own resource dictionary, parsed from the app's App.xaml: no copy of a style here.
                if (Application.Current is null) _ = new Application();
                if (!Application.Current!.Resources.Contains("UnpostedBillingCellStyle"))
                    Application.Current.Resources.MergedDictionaries.Add(AppXamlResources());

                foreach (var (row, included, left, file) in new[]
                         {
                             (Fixture("30996-01", 317, 6, InspectionAllowanceRules.Classify(new decimal?[] { 288m })), "288", "-29", "detail-fixture-number.png"),
                             (Fixture("30816-01", 400, 3, InspectionAllowanceRules.Classify(new decimal?[] { 99999m })), "Unlimited", "", "detail-fixture-unlimited.png"),
                             (Fixture("31178-01", 30, 0, InspectionAllowanceRules.Classify(new decimal?[] { 0m })), "Not set", "", "detail-fixture-notset.png"),
                             // The allowance read failed (FinancialsService.AllowanceFor gave null): it says so (row 2-18), never Not set.
                             (Fixture("31184-01", 0, 0, null), "could not be read", "", "detail-fixture-unread.png"),
                         })
                {
                    var (shownIncluded, shownLeft, n) = RenderAndRead(row, Path.Combine(dir, file));
                    written += n;
                    Assert.Equal(included, shownIncluded);
                    Assert.Equal(left, shownLeft);
                }

                foreach (var row in liveRows)
                {
                    var (shownIncluded, shownLeft, n) = RenderAndRead(row, Path.Combine(dir, $"detail-live-{row.Wbs1}.png"));
                    written += n;
                    Console.WriteLine($"LIVE PAGE {row.Wbs1}: included={shownIncluded} total={row.TotalInspections} lastMonth={row.LastMonthInspections} left={(shownLeft.Length == 0 ? "(blank)" : shownLeft)}");
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "Rendering the project detail page did not finish in time.");
        Assert.True(failure is null, $"The project detail page failed to build or render: {failure}");
        Assert.Equal(4 + liveRows.Count, written);
    }

    /// <summary>App.xaml's &lt;Application.Resources&gt; dictionary, read from the app's own file with its root's
    /// namespaces (clr-namespaces pinned to the app assembly) and its relative Sources resolved against the app.</summary>
    internal static ResourceDictionary AppXamlResources()
    {
        var text = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "App.xaml"));
        const string open = "<Application.Resources>", close = "</Application.Resources>";
        var inner = text.Substring(text.IndexOf(open, StringComparison.Ordinal) + open.Length);
        inner = inner.Substring(0, inner.IndexOf(close, StringComparison.Ordinal)).Trim();
        var rootTag = text.Substring(0, text.IndexOf('>'));
        var namespaces = string.Join(" ", System.Text.RegularExpressions.Regex.Matches(rootTag, "xmlns(:\\w+)?=\"[^\"]*\"")
            .Select(m => m.Value.Contains("clr-namespace:") && !m.Value.Contains(";assembly=") ? m.Value.TrimEnd('"') + ";assembly=Kor.Operations.App\"" : m.Value));
        Assert.StartsWith("<ResourceDictionary>", inner);
        inner = "<ResourceDictionary " + namespaces + ">" + inner.Substring("<ResourceDictionary>".Length);
        var context = new System.Windows.Markup.ParserContext { BaseUri = new Uri("pack://application:,,,/Kor.Operations.App;component/App.xaml", UriKind.Absolute) };
        return (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(inner, context);
    }

    private static T Ancestor<T>(DependencyObject from) where T : DependencyObject
    {
        for (var d = System.Windows.Media.VisualTreeHelper.GetParent(from); d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is T t) return t;
        throw new InvalidOperationException($"No {typeof(T).Name} above {from}.");
    }

    private static FinancialsProjectRow Fixture(string wbs1, int total, int lastMonth, InspectionAllowance? allowance) => new()
    {
        Wbs1 = wbs1, Name = "Fixture " + wbs1, TotalInspections = total, LastMonthInspections = lastMonth, InspectionAllowance = allowance,
    };

    private static (string Included, string Left, int Written) RenderAndRead(FinancialsProjectRow row, string path)
    {
        var window = new ProjectFinancialDetailWindow(row);
        var written = InspectionsWindowRenderTests.Render(window, path);
        var includedBlock = (TextBlock)window.FindName("InspectionsIncludedValue");
        var leftBlock = (TextBlock)window.FindName("InspectionsLeftValue");
        // On screen, not merely bound: the Summary row once ran off the right edge at the default width. Each figure's
        // right edge is measured inside the Summary CARD (the Border the row sits in, sized by the page), not the window
        // and not the row's own panel: a horizontal StackPanel reports the full width of everything in it, clipped or
        // not, so a check against it passed on the broken layout (tried, 27 Nov).
        foreach (var block in new[] { includedBlock, leftBlock })
        {
            var figure = (FrameworkElement)block.Parent;
            var card = Ancestor<System.Windows.Controls.Border>(figure);
            var right = figure.TranslatePoint(new Point(figure.ActualWidth, 0), card).X;
            Assert.True(figure.ActualWidth > 0 && card.ActualWidth > 0 && right <= card.ActualWidth,
                $"{block.Name} is not inside the {card.ActualWidth:0}px Summary card (its right edge is at {right:0}px).");
        }
        return (includedBlock.Text, leftBlock.Text, written);
    }

    /// <summary>The live rows through FinancialsService's own inspection load, on the app's registered Deltek factory.</summary>
    private static List<FinancialsProjectRow> LiveRows(params string[] wbs1)
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var factory = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<VpOdbcDsnFactory>(sp);
        var options = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var load = FinancialsService.LoadInspectionCountsSync(factory, DeltekCatalogValidator.ResolveCatalog(options.Catalog), new List<string>(wbs1), CancellationToken.None);
        Assert.NotNull(load.Allowances);
        var rows = new List<FinancialsProjectRow>();
        foreach (var w in wbs1)
        {
            var (total, lastMonth) = load.Counts.TryGetValue(w, out var c) ? c : (0, 0);
            rows.Add(new FinancialsProjectRow
            {
                Wbs1 = w, Name = "Live " + w, TotalInspections = total, LastMonthInspections = lastMonth,
                InspectionAllowance = load.Allowances!.TryGetValue(w, out var a) ? a : InspectionAllowanceRules.Classify(Array.Empty<decimal?>()),
            });
        }
        return rows;
    }
}

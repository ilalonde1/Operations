#nullable enable
using System.IO;
using System.Linq;
using System.Windows;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// D90 (Codex 20 Dec, round 2): Partner Financials says when a configured USD to CAD rate or a year-table entry was not
/// used, with the Financials window's own sentence (FinancialsViewModel.FxConfigProblems, W1).
/// COVERS: the view model's warning and its visibility, and that the view binds both. DOES NOT COVER: how OrgFx parses
/// (OrgFx tests) or the window's layout (no render). A same-class fault it would miss: a third screen that converts USD and
/// says nothing.
/// </summary>
public sealed class PartnerFinancialsFxConfigWarningTests
{
    private static PartnerFinancialsViewModel Vm(FinancialsOptions options)
        => new(new BilledFinancialsService(new DeltekOdbcOptions(), new FinancialsOptions()), options);

    [Fact]
    public void ARejectedYearEntry_IsSaid_AsTheFinancialsWindowSaysIt()
    {
        var options = new FinancialsOptions { UsdToCadRateByYear = "2024:1.3698,2025:1,36" };   // a decimal comma: "36" is rejected
        var vm = Vm(options);

        Assert.Equal(FinancialsViewModel.FxConfigProblems(options), vm.FxConfigWarning);
        Assert.Contains("\"36\"", vm.FxConfigWarning);
        Assert.Equal(Visibility.Visible, vm.FxConfigWarningVisibility);
    }

    [Fact]
    public void AWellFormedSetting_SaysNothing()
    {
        var vm = Vm(new FinancialsOptions { BilledUsdToCadRate = "1.36", UsdToCadRateByYear = "2024:~1.3698,2025:1.3985" });
        Assert.Null(vm.FxConfigWarning);
        Assert.Equal(Visibility.Collapsed, vm.FxConfigWarningVisibility);
    }

    [Fact]
    public void TheView_ShowsTheWarning()
    {
        var xaml = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Financials", "PartnerFinancialsView.xaml"));
        Assert.Contains("Visibility=\"{Binding FxConfigWarningVisibility}\"", xaml);
        Assert.Contains("Text=\"{Binding FxConfigWarning}\"", xaml);
    }
}

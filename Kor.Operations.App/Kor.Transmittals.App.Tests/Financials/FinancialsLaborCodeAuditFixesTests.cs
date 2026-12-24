#nullable enable
using System;
using System.IO;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Codex whole audit of 20 Dec, D06 (board row 10464): the Overview's hours and labour cost by labour code.
/// COMPARES, by running the code both labour loaders put every row through (FinancialsService.LaborByCode.Add) and
/// the note built from it (FinancialsService.LaborCodeNote): two stored spellings of one code on one job add; a ninth
/// code, a row with no code and a code that is not a number are kept apart from the columns and named in the note,
/// for hours and for cost; the eight named codes alone give no note.
/// COMPARES, by the TEXT of the source only: that the window shows the note and the view model takes it from the load.
/// DOES NOT COMPARE: the two SQL reads against Deltek, what the window draws, or any figure of the row builder.
/// A same-class fault it would NOT catch: a third reader of tkDetail by labour code written without LaborByCode
/// (the detail window and PM Tools have their own reads, which this pass did not change).
/// </summary>
public sealed class FinancialsLaborCodeAuditFixesTests
{
    private static FinancialsService.LaborByCode Read(params (string Job, object? Code, double Amount)[] rows)
    {
        var read = new FinancialsService.LaborByCode();
        foreach (var (job, code, amount) in rows) read.Add(job, code, amount);
        return read;
    }

    [Fact]
    public void D06_TwoSpellingsOfOneCodeOnOneJob_Add_ForHoursAndForCost()
    {
        var hours = Read(("24001", "10", 5.0), ("24001", "010", 3.0), ("24001", 10, 1.5), ("24002", "10", 7.0));
        Assert.Equal(9.5, hours.ByCode[("24001", LaborCodes.Engineering)], 6);
        Assert.Equal(7.0, hours.ByCode[("24002", LaborCodes.Engineering)], 6);

        var cost = Read(("24001", " 20 ", 400.0), ("24001", "020", 250.0));
        Assert.Equal(650.0, cost.ByCode[("24001", LaborCodes.Drafting)], 6);

        Assert.Empty(hours.Unplaced);
        Assert.Null(FinancialsService.LaborCodeNote(hours, cost));
    }

    [Fact]
    public void D06_ANinthCode_IsNotInAColumn_AndTheNoteNamesItsHoursCostAndJobs()
    {
        var hours = Read(("24001", "10", 5.0), ("24001", "90", 12.0), ("24002", "090", 2.5));
        var cost = Read(("24001", "10", 500.0), ("24001", "90", 1_200.0), ("24003", 90, 300.0));

        Assert.Equal(5.0, hours.ByCode[("24001", LaborCodes.Engineering)], 6);
        Assert.DoesNotContain(hours.ByCode.Keys, k => k.LaborCode == 90);
        Assert.Equal(14.5, hours.Unplaced["90"].Amount, 6);
        Assert.Equal(1_500.0, cost.Unplaced["90"].Amount, 6);

        var note = FinancialsService.LaborCodeNote(hours, cost);
        Assert.NotNull(note);
        Assert.StartsWith("Labour codes: 3 job(s)", note, StringComparison.Ordinal);
        Assert.Contains("code 90 (" + 14.5.ToString("N1") + " hours, " + 1_500.0.ToString("N0") + " of labour cost", note, StringComparison.Ordinal);
        Assert.Contains("3 job(s))", note, StringComparison.Ordinal);
        Assert.Contains("left out", note, StringComparison.Ordinal);
    }

    [Fact]
    public void D06_NoCode_AndACodeThatIsNotANumber_AreUnknownCodesToo()
    {
        var hours = Read(("24001", null, 4.0), ("24001", "", 1.0), ("24002", "ENG", 6.0), ("24002", DBNull.Value, 2.0));
        var cost = Read(("24001", null, 90.0));

        Assert.Empty(hours.ByCode);
        Assert.Equal(7.0, hours.Unplaced[FinancialsService.LaborByCode.NoCode].Amount, 6);
        Assert.Equal(6.0, hours.Unplaced["ENG"].Amount, 6);

        var note = FinancialsService.LaborCodeNote(hours, cost);
        Assert.NotNull(note);
        Assert.StartsWith("Labour codes: 2 job(s)", note, StringComparison.Ordinal);
        Assert.Contains("code ENG (", note, StringComparison.Ordinal);
        Assert.Contains("no code (" + 7.0.ToString("N1") + " hours, " + 90.0.ToString("N0") + " of labour cost", note, StringComparison.Ordinal);
    }

    /// <summary>Review 6623: the sum is over every job, so a zero can hide a plus and a minus; the code is still named, and the
    /// note speaks of lines and of unconverted cost, so it claims no hours it does not show and no single currency.</summary>
    [Fact]
    public void D06_ACodeWhoseLinesSumToZero_IsStillNamed_AndTheNoteClaimsNoHours()
    {
        var hours = Read(("24001", "90", 5.0), ("24002", "90", -5.0));
        var note = FinancialsService.LaborCodeNote(hours, new FinancialsService.LaborByCode());

        Assert.NotNull(note);
        Assert.StartsWith("Labour codes: 2 job(s) have timesheet lines on a labour code", note, StringComparison.Ordinal);
        Assert.DoesNotContain("have hours or cost", note, StringComparison.Ordinal);
        Assert.Contains("code 90 (" + 0.0.ToString("N1") + " hours, " + 0.0.ToString("N0") + " of labour cost as Deltek stores it, not converted, 2 job(s))", note, StringComparison.Ordinal);
    }

    [Fact]
    public void D06_TheEightNamedCodes_EachReachTheirColumn_AndGiveNoNote()
    {
        var read = new FinancialsService.LaborByCode();
        foreach (var code in FinancialsService.LaborByCode.ColumnCodes) read.Add("24001", code, 1.0);

        Assert.Equal(8, FinancialsService.LaborByCode.ColumnCodes.Count);
        Assert.Equal(8, read.ByCode.Count);
        Assert.Empty(read.Unplaced);
        Assert.Null(FinancialsService.LaborCodeNote(read, new FinancialsService.LaborByCode()));
    }

    [Fact]
    public void D06_TheNote_IsOnTheSnapshot_TheViewModel_AndTheWindow()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        var service = File.ReadAllText(Path.Combine(root, "Kor.Operations.App", "Financials", "FinancialsService.cs"));
        var vm = File.ReadAllText(Path.Combine(root, "Kor.Operations.App", "Financials", "FinancialsViewModel.cs"));
        var xaml = File.ReadAllText(Path.Combine(root, "Kor.Operations.App", "Financials", "FinancialsWindow.xaml"));

        Assert.Contains("LaborCodeNote = LaborCodeNote(t3.Result, t3b.Result, usdJobs.Contains),", service, StringComparison.Ordinal);
        Assert.DoesNotContain("result[(wbs1, laborCode)] =", service, StringComparison.Ordinal);   // the assignment that overwrote
        Assert.Contains("public string? LaborCodeNote => LastSnapshot?.LaborCodeNote;", vm, StringComparison.Ordinal);
        Assert.Contains("OnPropertyChanged(nameof(LaborCodeNote));", vm, StringComparison.Ordinal);
        Assert.Contains("Text=\"{Binding LaborCodeNote}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Visibility=\"{Binding LaborCodeNoteVisibility}\"", xaml, StringComparison.Ordinal);
    }
}

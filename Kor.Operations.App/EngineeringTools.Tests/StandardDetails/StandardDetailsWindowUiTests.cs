using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The Standard Details window's fixes from the 8 Dec walk: the list filters as you type; Approve is off for what is already
/// approved; the line under a drawing is a date, not the capture's machine text; and a long Tools action shows a busy band
/// and turns the Tools menu off.
///
/// Covers: the debounce (many keystrokes, one search with the last text; a query already loaded is not searched again; Enter
/// searches at once), the Approve rule, the caption format, and the busy band's state on a built window (rendered to
/// standard-details-busy.png; Publish and Save layout are never run). Does not cover: the database search itself, the band
/// during a real Publish or Save layout (they write the MASTER and the office sets), or column widths (looked at in the
/// app's render). A same-class fault it would NOT catch: a long action other than Publish, Save layout and Sync Part Images
/// that does not call ShowLongRunning.
/// </summary>
[Collection("One WPF Application per test process")]
public sealed class StandardDetailsWindowUiTests
{
    [Fact]
    public void Typing_searches_once_after_the_pause_with_the_last_text()
    {
        var searched = RunOnDispatcher(async dispatcher =>
        {
            var text = "";
            var runs = new List<string>();
            var search = new SearchAsYouType(TimeSpan.FromMilliseconds(80), () => text, () => { runs.Add(text); return Task.CompletedTask; }, dispatcher);
            search.Loaded("");
            foreach (var typed in new[] { "s", "st", "ste", "stee", "steel" })
            {
                text = typed;
                search.TextChanged();
                await Task.Delay(20);
            }

            await Task.Delay(400);
            search.Loaded(text); // the search loaded the list with it

            // A box set by code to what the list already holds (a jump clears it, then loads): no second search.
            search.TextChanged();
            await Task.Delay(400);

            // Enter: at once, even with nothing changed.
            await search.NowAsync();
            return runs;
        });

        Assert.Equal(new[] { "steel", "steel" }, searched);
    }

    [Theory]
    //          mayDecide promoter detailOrPart status      submitted  enabled
    [InlineData(true,     true,    true,        "Pending",  false,     true)]
    [InlineData(true,     true,    true,        "Held",     false,     true)]
    [InlineData(true,     true,    true,        "Rejected", false,     true)]
    [InlineData(true,     true,    true,        "Approved", false,     false)] // the 8 Dec walk: it stayed enabled
    [InlineData(false,    true,    true,        "Pending",  false,     false)]
    [InlineData(true,     false,   true,        "Pending",  false,     false)]
    [InlineData(true,     true,    false,       null,       true,      true)]
    [InlineData(true,     true,    false,       null,       false,     false)]
    public void Approve_is_for_what_is_not_yet_approved(bool mayDecide, bool hasPromoter, bool isDetailOrPart, string? status, bool submitted, bool enabled)
        => Assert.Equal(enabled, StandardDetailsWindow.CanApprove(mayDecide, hasPromoter, isDetailOrPart, status, submitted));

    [Fact]
    public void The_line_under_a_drawing_is_the_capture_date()
    {
        var pacific = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
        // 2026-10-30T21:59:38 UTC is the afternoon of 30 Oct in Vancouver; 05:00 UTC on 31 Oct is still the 30th there.
        Assert.Equal("captured 30 Oct 2026", StandardDetailsWindow.CaptureCaption(new DateTime(2026, 10, 30, 21, 59, 38, DateTimeKind.Utc), pacific));
        Assert.Equal("captured 30 Oct 2026", StandardDetailsWindow.CaptureCaption(new DateTime(2026, 10, 31, 5, 0, 0, DateTimeKind.Utc), pacific));
        Assert.Equal("No captured drawing.", StandardDetailsWindow.CaptureCaption(null, pacific));
    }

    [Fact]
    public void A_long_tools_action_shows_a_busy_band_and_turns_tools_off()
    {
        var outputDirectory = Path.Combine(Path.GetTempPath(), "kor-intake-screens");
        Directory.CreateDirectory(outputDirectory);
        Exception? failure = null;
        string during = "", after = "";

        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });

                // Built, never shown: Loaded (the database) never runs.
                var window = new StandardDetailsWindow();
                window.ShowLongRunning("Saving the MASTER's layout to the office sets: about 4 minutes the first time. Nothing changes in Revit.");
                during = $"{window.LongRunningPanel.Visibility}|{window.LongRunningBar.IsIndeterminate}|{window.ToolsButton.IsEnabled}|{window.AddDetailButton.IsEnabled}|{window.IsLongRunning}";

                var root = (FrameworkElement)window.Content;
                var size = new Size(window.Width, window.Height);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(Path.Combine(outputDirectory, "standard-details-busy.png"))) encoder.Save(stream);

                window.EndLongRunning();
                after = $"{window.LongRunningPanel.Visibility}|{window.ToolsButton.IsEnabled}|{window.AddDetailButton.IsEnabled}|{window.IsLongRunning}";
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "Rendering the busy band did not finish within two minutes.");
        Assert.True(failure is null, $"The busy band failed: {failure}");
        Assert.Equal("Visible|True|False|False|True", during);
        Assert.Equal("Collapsed|True|True|False", after);
    }

    [Fact]
    public void Counts_read_singular_and_plural()
    {
        Assert.Equal("1 sheet", StandardDetailsWindow.Plural(1, "sheet"));
        Assert.Equal("1 collection", StandardDetailsWindow.Plural(1, "collection"));
        Assert.Equal("57 sheets", StandardDetailsWindow.Plural(57, "sheet"));
        Assert.Equal("0 parts", StandardDetailsWindow.Plural(0, "part"));
    }

    [Fact]
    public void Long_tools_actions_say_their_measured_time()
    {
        // walk 2, 8 Dec: Save layout 12:08:35-12:14:04 (5.5 min), Publish to Master 10:12-10:32 (20 min)
        Assert.Equal("about 5-6 minutes", StandardDetailsWindow.SaveLayoutDuration);
        Assert.Equal("about 20 minutes", StandardDetailsWindow.PublishDuration);
    }

    /// <summary>Walk 2, 8 Dec: after Find sets, choosing "New set…" left the chosen set's instructions in the box, and Add to
    /// set (which reads the box) would have saved them with the new set. Instructions typed before any set was shown stay.</summary>
    [Fact]
    public void A_new_set_does_not_inherit_the_previous_sets_instructions()
    {
        Exception? failure = null;
        string withSet = "", afterNew = "", typedKept = "", newLabel = "", afterOffice = "";
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var apply = typeof(SheetComposerWindow).GetMethod("ApplySetChoices", Private)!;
                SheetComposerWindow Build() => new(new KorStandardsReadRepository("Server=.;Database=x;Integrated Security=true;"), null,
                    canPublish: false, projectSetWriter: new KorStandardsPromoterRepository("Server=.;Database=x;Integrated Security=true;"),
                    canContribute: true, actorIdentity: "test");

                var window = Build();
                window.ProjectNumberBox.Text = "30816-02";
                var set = new ProjectSetRow(41, "job", "30816-02", "Typical details", "Use the project's own grid lines.", 3);
                apply.Invoke(window, new object?[] { new[] { set }, set.Id });
                withSet = window.ProjectInstructionsBox.Text;
                window.SetCombo.SelectedItem = window.SetCombo.Items[window.SetCombo.Items.Count - 1]; // "New set…", as a user picks it
                afterNew = window.ProjectInstructionsBox.Text;
                newLabel = window.NewSetNameBox.Visibility.ToString();

                // Review 4935: a set chosen, the office sets opened and closed again - the set's instructions come back with the job,
                // the choices are empty ("New set…" until Find sets), so they must not stay for Add to set to give a new set.
                var gatekeeper = new SheetComposerWindow(new KorStandardsReadRepository("Server=.;Database=x;Integrated Security=true;"), null,
                    canPublish: true, projectSetWriter: new KorStandardsPromoterRepository("Server=.;Database=x;Integrated Security=true;"),
                    canContribute: true, actorIdentity: "test");
                gatekeeper.ProjectNumberBox.Text = "30816-02";
                apply.Invoke(gatekeeper, new object?[] { new[] { set }, set.Id });
                gatekeeper.OfficeSetsCheckBox.IsChecked = true;
                gatekeeper.OfficeSetsCheckBox.IsChecked = false;
                afterOffice = $"{gatekeeper.ProjectNumberBox.Text}|{gatekeeper.ProjectInstructionsBox.Text}|{gatekeeper.SetCombo.SelectedItem}";

                // Typed before any set was shown: the user's own, kept when the (empty) choices are applied.
                var fresh = Build();
                fresh.ProjectNumberBox.Text = "30816-03";
                fresh.ProjectInstructionsBox.Text = "Typed by the engineer.";
                apply.Invoke(fresh, new object?[] { Array.Empty<ProjectSetRow>(), null });
                typedKept = fresh.ProjectInstructionsBox.Text;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The composer did not build within a minute.");
        Assert.True(failure is null, $"The composer failed: {failure}");
        Assert.Equal("Use the project's own grid lines.", withSet);
        Assert.Equal("", afterNew);
        Assert.Equal("Visible", newLabel);
        Assert.Equal("Typed by the engineer.", typedKept);
        Assert.Equal("30816-02||New set…", afterOffice);
    }

    /// <summary>Row 9672: Retire set takes the chosen set out of the list once detail.RetireProjectSet says yes, leaves it when the
    /// procedure refuses, and is gated by the SET's owner: a contributor can retire a job set, never an office set (the procedure
    /// is not even called). The database is stood in for by the window's retire call; the real procedure is the live test in
    /// ProjectSetTests. Not covered: the modal reason dialog itself (its rule is ReasonRefusal, tested there; it is rendered).</summary>
    [Fact]
    public void Retire_set_removes_the_set_from_the_list_and_is_gated_by_the_sets_owner()
    {
        var outcome = RunOnDispatcher(async dispatcher =>
        {
            if (Application.Current is null) _ = new Application();
            Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
            });
            const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var apply = typeof(SheetComposerWindow).GetMethod("ApplySetChoices", Private)!;
            var retireField = typeof(SheetComposerWindow).GetField("_retireProjectSet", Private)!;
            var calls = new List<string>();
            SheetComposerWindow Build(bool canPublish, bool refuse)
            {
                var w = new SheetComposerWindow(new KorStandardsReadRepository("Server=.;Database=x;Integrated Security=true;"), null,
                    canPublish: canPublish, projectSetWriter: new KorStandardsPromoterRepository("Server=.;Database=x;Integrated Security=true;"),
                    canContribute: true, actorIdentity: "contributor@kor");
                retireField.SetValue(w, (Func<int, string, string, Task<(bool ok, string message)>>)((id, reason, by) =>
                {
                    calls.Add($"{id}|{reason}|{by}");
                    return Task.FromResult(refuse
                        ? (false, "RetireProjectSet: that project set does not exist or is already retired.")
                        : (true, "Set retired."));
                }));
                return w;
            }

            static string Listed(SheetComposerWindow w) => string.Join(";", System.Linq.Enumerable.Cast<object>(w.SetCombo.Items));

            // A contributor, one job set chosen: the button is on; retiring it empties the list down to "New set…".
            var mistake = new ProjectSetRow(77, "job", "30816-02", "Saved by mistake", "", 1);
            var window = Build(canPublish: false, refuse: false);
            window.ProjectNumberBox.Text = "30816-02";
            apply.Invoke(window, new object?[] { new[] { mistake }, mistake.Id });
            var enabledBefore = window.RetireSetButton.IsEnabled;
            var retired = await window.RetireSetAsync(mistake, "Saved under the wrong project number.");
            var after = $"{retired.ok}|{Listed(window)}|{window.RetireSetButton.IsEnabled}|{window.SummaryText.Text}";

            // The procedure refuses: nothing leaves the list, and its words come back.
            var refusing = Build(canPublish: false, refuse: true);
            refusing.ProjectNumberBox.Text = "30816-02";
            apply.Invoke(refusing, new object?[] { new[] { mistake }, mistake.Id });
            var refused = await refusing.RetireSetAsync(mistake, "Saved under the wrong project number.");
            var afterRefusal = $"{refused.ok}|{refused.message}|{Listed(refusing)}";

            // An office set in front of a contributor (not a publisher): the button is off and the procedure is never called.
            var office = new ProjectSetRow(5, "office", "office", "Concrete standard sheets", "", 12);
            var contributor = Build(canPublish: false, refuse: false);
            apply.Invoke(contributor, new object?[] { new[] { office }, office.Id });
            var officeByContributor = $"{contributor.RetireSetButton.IsEnabled}|{(await contributor.RetireSetAsync(office, "The gatekeeper should decide this one.")).ok}|{Listed(contributor)}";

            // The gatekeeper may retire an office set, and is told it left the office standard sheets (not "project office").
            var gatekeeper = Build(canPublish: true, refuse: false);
            apply.Invoke(gatekeeper, new object?[] { new[] { office }, office.Id });
            var officeByGatekeeper = $"{gatekeeper.RetireSetButton.IsEnabled}|{(await gatekeeper.RetireSetAsync(office, "Superseded by the 2027 office sheets.")).ok}|{gatekeeper.SummaryText.Text}";

            // Other sets remain: the retired one goes, the first left is chosen, and a sheet of the retired set that was open on
            // the canvas is forgotten (Update in set must not aim at a retired set).
            var keep = new ProjectSetRow(78, "job", "30816-02", "Typical details", "", 2);
            var several = Build(canPublish: false, refuse: false);
            several.ProjectNumberBox.Text = "30816-02";
            apply.Invoke(several, new object?[] { new[] { keep, mistake }, mistake.Id });
            typeof(SheetComposerWindow).GetField("_openSheetId", Private)!.SetValue(several, (int?)501);
            typeof(SheetComposerWindow).GetField("_openSheetSetId", Private)!.SetValue(several, (int?)mistake.Id);
            await several.RetireSetAsync(mistake, "Saved under the wrong project number.");
            var severalAfter = $"{Listed(several)}|{several.SetCombo.SelectedItem}|{typeof(SheetComposerWindow).GetField("_openSheetId", Private)!.GetValue(several) is null}|{several.RetireSetButton.IsEnabled}";

            // "New set…" chosen: nothing to retire.
            var fresh = Build(canPublish: false, refuse: false);
            apply.Invoke(fresh, new object?[] { Array.Empty<ProjectSetRow>(), null });
            var nothingChosen = $"{fresh.RetireSetButton.IsEnabled}";

            return new[] { $"{enabledBefore}", after, afterRefusal, officeByContributor, officeByGatekeeper, nothingChosen, string.Join(",", calls), severalAfter };
        });

        Assert.Equal("True", outcome[0]);
        Assert.Equal("True|New set…|False|Retired the set \"Saved by mistake\": it is no longer listed for project 30816-02. Its sheets stay in the record.", outcome[1]);
        Assert.Equal("False|RetireProjectSet: that project set does not exist or is already retired.|Saved by mistake  (1 sheet);New set…", outcome[2]);
        Assert.Equal("False|False|Concrete standard sheets  (12 sheets);New set…", outcome[3]);
        Assert.Equal("True|True|Retired the set \"Concrete standard sheets\": it is no longer listed for the office standard sheets. Its sheets stay in the record.", outcome[4]);
        Assert.Equal("False", outcome[5]);
        // Exactly four calls reached the database stand-in - the job set, the refused one, the gatekeeper's office set and the
        // set among several - with the reason and actor; the contributor's office-set attempt never did.
        Assert.Equal("77|Saved under the wrong project number.|contributor@kor,77|Saved under the wrong project number.|contributor@kor,"
            + "5|Superseded by the 2027 office sheets.|contributor@kor,77|Saved under the wrong project number.|contributor@kor", outcome[6]);
        Assert.Equal("Typical details  (2 sheets);New set…|Typical details  (2 sheets)|True|True", outcome[7]);
    }


    [Fact]
    public void The_retire_set_dialog_words_an_office_set_as_the_office_standard_sheets()
    {
        Exception? failure = null;
        string job = "", office = "";
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                if (System.Windows.Application.Current is null) _ = new System.Windows.Application();
                System.Windows.Application.Current!.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                string Words(ProjectSetRow set)
                {
                    var w = RetireDetailWindow.ForProjectSet(set);
                    return w.PromptText.Text + "|" + w.WarningText.Text;
                }

                job = Words(new ProjectSetRow(77, "job", "30816-02", "Saved by mistake", "", 1));
                office = Words(new ProjectSetRow(5, "office", "office", "Concrete standard sheets", "", 12));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The dialog did not build within a minute.");
        Assert.True(failure is null, $"The dialog failed: {failure}");
        Assert.StartsWith("Project 30816-02, 1 sheet.|It leaves the set list for this project,", job);
        Assert.StartsWith("An office standard set, 12 sheets.|It leaves the set list of the office standard sheets,", office);
        Assert.DoesNotContain("project", office);
    }

    private static T RunOnDispatcher<T>(Func<Dispatcher, Task<T>> body)
    {
        T result = default!;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var frame = new DispatcherFrame();
            dispatcher.InvokeAsync(async () =>
            {
                try { result = await body(dispatcher); }
                catch (Exception ex) { failure = ex; }
                finally { frame.Continue = false; }
            });
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The dispatcher test did not finish.");
        Assert.True(failure is null, $"The dispatcher test failed: {failure}");
        return result;
    }
}

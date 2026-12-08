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

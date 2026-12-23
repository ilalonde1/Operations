#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Kor.Operations.TestSupport;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The guard that keeps test windows off the desk of whoever is working at this PC (<see cref="TestWindows"/>; 22 Dec 2026: every
/// Standard Details test run put windows on the owner's screen and took his keyboard). This file is compiled into both test
/// assemblies that open windows, so each can run it.
/// Covers: the rule that says a rectangle touches the desktop; that a window Windows would itself put ON the desktop (CenterOwner
/// with no owner, the Standard Details windows' own setting) is off it by the time it is visible, is a tool window that cannot be
/// activated, and that Activate() and Focus() on it are refused; that the guard has found nothing so far in this test process.
/// Does not cover: tests that run AFTER the last of these (xunit orders them as it likes - the guard's own throw on the window's
/// thread is what fails those); popups, which are reported but not moved; KOR_TEST_WINDOWS_PROOF=1, under which the second test
/// is expected to fail (that run exists to see the guard fail).
/// A same-class fault it would NOT catch: a window put on the desktop by another process a test starts.
/// </summary>
[Collection("One WPF Application per test process")]
public sealed class TestWindowGuardTests
{
    [Fact]
    public void A_rectangle_touches_the_desktop_only_when_it_shares_area_with_it()
    {
        static TestWindows.NativeRect R(int left, int top, int width, int height) => new() { Left = left, Top = top, Right = left + width, Bottom = top + height };
        var twoScreens = R(-1920, 0, 3840, 1080); // one monitor left of the main one
        Assert.True(TestWindows.Intersects(R(127, 0, 1562, 1125), twoScreens));     // 'Standards Registers' as logged on 22 Dec
        Assert.True(TestWindows.Intersects(R(-1204, 500, 166, 100), twoScreens));   // on the left monitor
        Assert.True(TestWindows.Intersects(R(-25000, 0, 25001, 100), twoScreens));  // one pixel column of it
        Assert.False(TestWindows.Intersects(R(-25000, -25000, 2000, 1250), twoScreens));
        Assert.False(TestWindows.Intersects(R(1920, 0, 800, 600), twoScreens));     // beside the right edge, sharing none
        Assert.False(TestWindows.Intersects(R(100, 100, 0, 0), twoScreens));        // nothing to see
    }

    [Fact]
    public void A_window_Windows_would_put_on_the_desktop_is_off_it_when_shown_and_cannot_take_the_keyboard()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("KOR_SD_UI_HOST"))) return; // the guard is off for the host
        var seen = new List<string>();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                // CenterOwner with no owner: WPF drops Left/Top and Windows picks a place on the desktop (measured 22 Dec).
                var window = new Window
                {
                    Title = "test window guard", Width = 300, Height = 200, Left = TestWindows.OffScreen, Top = TestWindows.OffScreen,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = true,
                };
                try
                {
                    window.Show(); // ShowActivated is left on: the keyboard is asked for, and refused
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    var (at, style) = TestWindows.StateOf(window);
                    seen.Add($"on the desktop {TestWindows.OnDesktop(at)}");
                    seen.Add($"cannot be activated {(style & 0x08000000L) != 0}, tool window {(style & 0x80L) != 0}, taskbar button {(style & 0x40000L) != 0}");
                    seen.Add($"Activate {window.Activate()}, Focus {window.Focus()}, active {window.IsActive}");
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    seen.Add($"the guard reads {TestWindows.Read().Count} faults");
                }
                finally
                {
                    window.Close();
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The window did not open and close within 30 seconds.");
        Assert.True(failure is null, $"{failure}");
        Assert.Equal(new[]
        {
            "on the desktop False",
            "cannot be activated True, tool window True, taskbar button False",
            "Activate False, Focus False, active False",
            "the guard reads 0 faults",
        }, seen);
    }

    /// <summary>The guard arms itself at assembly load, and that must start no WPF and read no configuration: a live run points the
    /// process at the built app's config first and refuses if anything read it earlier (22 Dec 2026: the guard's first version
    /// did, and every live Financials test refused). Covers what the module initializer of THIS assembly brought into the process.
    /// Does not cover what a test or a fixture reads later; Kor.Operations.App.Tests' TestAssemblyLoadTests reads the code as well.</summary>
    [Fact]
    public void Loading_this_test_assembly_read_no_configuration_and_started_no_WPF()
    {
        var unwanted = new List<string>();
        foreach (var name in TestWindows.LoadedByStart)
            if (TestWindows.StartedWpfOrConfiguration(name)) unwanted.Add(name);
        Assert.True(unwanted.Count == 0,
            $"The module initializer of this test assembly loaded {string.Join(", ", unwanted)} (everything it loaded: {string.Join(", ", TestWindows.LoadedByStart)}).");
    }

    [Fact]
    public void No_test_window_has_been_on_the_desktop_or_taken_the_keyboard_so_far()
        => Assert.True(TestWindows.Faults.Count == 0, string.Join(Environment.NewLine, TestWindows.Faults));
}

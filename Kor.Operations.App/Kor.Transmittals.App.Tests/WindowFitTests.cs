using System;
using System.Threading;
using System.Windows;
using Kor.Operations;
using Xunit;

namespace Kor.Operations.App.Tests;

/// <summary>
/// A window larger than the screen used to open with its title bar above the top edge (BD Director, 1680 × 980,
/// on a 1536 × 912 work area). Covers: shrinking to the work area, lowering a MinWidth/MinHeight that would
/// otherwise block the shrink, moving fully on screen, and leaving a window that already fits on a second
/// monitor where it is; that Fit(Window) acts with the tests' switch off and does nothing with it on.
/// Does NOT cover: the per-monitor DPI lookup itself (needs a real monitor) or windows that are maximised on open
/// (left alone by design). Since 22 Dec 2026 it no longer covers Register()'s class handler on a window that is really
/// shown: that test opened an oversized window in the middle of the real desktop, and once Register had run every later
/// test window of the process was pulled onto the screen of whoever was working at the PC. Nothing in a test process calls
/// Register now, and WindowFit.OffInTests is on in both test assemblies (TestWindows; WindowFitSwitchTests).
/// </summary>
public sealed class WindowFitTests
{
    [Fact]
    public void AWindowBiggerThanTheScreenShrinksAndItsTitleBarComesBackOnScreen()
    {
        RunSta(() =>
        {
            var w = new Window { Width = 1680, Height = 980, MinWidth = 1100, MinHeight = 720, Left = -72, Top = -34 };
            WindowFit.Fit(w, new Rect(0, 0, 1536, 912));
            Assert.Equal(1536, w.Width);
            Assert.Equal(912, w.Height);
            Assert.Equal(0, w.Left);
            Assert.Equal(0, w.Top);
        });
    }

    [Fact]
    public void AMinimumSizeLargerThanTheScreenIsLoweredSoTheShrinkTakes()
    {
        RunSta(() =>
        {
            var w = new Window { Width = 1680, Height = 940, MinWidth = 1600, MinHeight = 820, Left = 0, Top = 0 };
            WindowFit.Fit(w, new Rect(0, 0, 1366, 728));
            Assert.Equal(1366, w.Width);
            Assert.Equal(728, w.Height);
            Assert.True(w.MinHeight <= 728);
        });
    }

    [Fact]
    public void AWindowThatFitsOnASecondMonitorIsLeftWhereItIs()
    {
        RunSta(() =>
        {
            var w = new Window { Width = 1200, Height = 800, Left = 2000, Top = 100 };
            WindowFit.Fit(w, new Rect(1920, 0, 1920, 1040));
            Assert.Equal(1200, w.Width);
            Assert.Equal(800, w.Height);
            Assert.Equal(2000, w.Left);
            Assert.Equal(100, w.Top);
        });
    }

    /// <summary>Fit(Window) - the one the app's class handler calls - still acts when the tests' switch is off, and does nothing
    /// when it is on. The window is never shown, so nothing reaches the desktop: with no handle Fit reads the primary work area,
    /// and only the window's own Left, Top, Width and Height are read back. The switch is off for these few lines alone.</summary>
    [Fact]
    public void FitOnAWindowActsWithTheTestsSwitchOffAndDoesNothingWithItOn()
    {
        RunSta(() =>
        {
            var area = SystemParameters.WorkArea;
            Window Oversized() => new Window { Width = area.Width + 300, Height = area.Height + 200, Left = -20000, Top = -20000 };
            var was = WindowFit.OffInTests;
            Assert.True(was, "the test assembly's module initializer (TestWindows) did not stand WindowFit down");
            var fitted = Oversized();
            try
            {
                WindowFit.OffInTests = false;
                WindowFit.Fit(fitted);
            }
            finally
            {
                WindowFit.OffInTests = was;
            }

            var bounds = new Rect(fitted.Left, fitted.Top, fitted.Width, fitted.Height);
            Assert.True(area.Contains(new Rect(bounds.X + 0.5, bounds.Y + 0.5, Math.Max(0, bounds.Width - 1), Math.Max(0, bounds.Height - 1))),
                $"window {bounds} not inside the work area {area}");

            var left = Oversized();
            WindowFit.Fit(left);
            Assert.Equal((-20000d, -20000d, area.Width + 300, area.Height + 200), (left.Left, left.Top, left.Width, left.Height));
        });
    }

    private static void RunSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}

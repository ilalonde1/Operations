#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Kor.Operations.TestSupport;

/// <summary>
/// Keeps every window a test opens off the desk of whoever is working at this PC, and fails the test that puts one there.
/// Compiled into BOTH test assemblies that open windows (Kor.Operations.EngineeringTools.Tests holds the file,
/// Kor.Operations.App.Tests links it); a module initializer starts it before any test of the assembly runs.
///
/// WHY (22 Dec 2026): every run of the Standard Details tests put windows on the owner's screen and took his keyboard.
/// Measured that day with three small windows: a WPF window whose WindowStartupLocation is CenterOwner (the XAML of every
/// Standard Details window) and that has NO owner ignores its Left/Top and is put by Windows at a default place ON the
/// desktop; with an owner that is off the screen, WPF moves it onto the nearest monitor. Only Manual keeps Left/Top.
///
/// What it does, for every Window of the test process, at the window's first SizeChanged with a handle (measured: the handle
/// exists and the window is not yet visible, so nothing is seen):
///  1. WindowFit is stood down (WindowFit.OffInTests) - it moves an off-screen window back onto its monitor.
///  2. A window whose rectangle touches the real desktop is moved to -20000,-20000.
///  3. The window gets WS_EX_NOACTIVATE and WS_EX_TOOLWINDOW (no taskbar button, not in Alt+Tab), and its thread gets a hook
///     that refuses every activation and focus change (WH_CBT), so Activate() and Focus() cannot take the foreground.
///     A test therefore never has an active window or real keyboard focus.
///  4. THE GUARD: ten times a second on each thread that has opened a window, and wherever a test calls <see cref="Check"/>,
///     every visible top-level window of this process is read from Windows; one that touches the desktop, or one that is the
///     foreground window, throws on that thread's dispatcher - so the test pumping it fails - naming the window, its
///     rectangle and the desktop's. Every fault is also kept in <see cref="Faults"/>.
///
/// Covers: WPF Windows (step 2-3) and every visible top-level window of the process, popups and message boxes included (step 4).
/// Does not cover: a window shown and closed between two ticks without the thread's dispatcher running; a test that swallows
/// the exception (it stays in Faults, which TestWindowGuardTests reads, but only for the tests that ran before it);
/// a window of another process a test starts. Off when KOR_SD_UI_HOST is set: that host exists to be moved onto the screen by
/// the walk that drives it. KOR_TEST_WINDOWS_PROOF=1 turns step 2 off (the guard's own proof run: the guard must then fail).
/// A same-class fault it would NOT catch: a popup (a ComboBox list, a tooltip) that WPF places on the desktop is reported by
/// the guard but not moved - it is not a Window.
/// </summary>
internal static class TestWindows
{
    internal const double OffScreen = -20000;

    private static readonly object Gate = new();
    private static readonly List<string> Found = new();
    private static readonly HashSet<string> Reported = new(StringComparer.Ordinal);
    private static readonly ConditionalWeakTable<Window, object> Seen = new();
    private static readonly HookProc RefuseActivation = OnCbt; // kept alive for as long as the process: Windows holds only the pointer
    private static readonly bool Hosting = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("KOR_SD_UI_HOST"));
    private static readonly bool Proof = Environment.GetEnvironmentVariable("KOR_TEST_WINDOWS_PROOF") == "1";

    [ThreadStatic] private static bool _threadReady;

    /// <summary>Every fault the guard has found in this process so far, oldest first.</summary>
    internal static IReadOnlyList<string> Faults
    {
        get { lock (Gate) return Found.ToArray(); }
    }

#pragma warning disable CA2255 // a module initializer in a test assembly: it must run before any test opens a window
    [ModuleInitializer]
    internal static void Start()
#pragma warning restore CA2255
    {
        WindowFit.OffInTests = true;
        if (Hosting) return;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnSizeChanged));
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not Window window || Seen.TryGetValue(window, out _)) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return; // measured without being shown: nothing on any screen yet
        Seen.Add(window, Gate);
        if (!_threadReady)
        {
            _threadReady = true;
            SetWindowsHookEx(5 /* WH_CBT */, RefuseActivation, IntPtr.Zero, GetCurrentThreadId());
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) => Check();
            timer.Start();
        }

        Quiet(handle);
        // WPF writes the extended style again when the window is shown (ShowInTaskbar): once more after that.
        window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => Quiet(new WindowInteropHelper(window).Handle)));
        if (!Proof && GetWindowRect(handle, out var at) && OnDesktop(at))
        {
            window.Left = OffScreen;
            window.Top = OffScreen;
        }
    }

    /// <summary>Throws, naming it, if a visible top-level window of this process touches the desktop or is the foreground window.
    /// A fault already thrown once is not thrown again (it stays in <see cref="Faults"/>).</summary>
    internal static void Check()
    {
        if (Hosting) return;
        var fresh = new List<string>();
        foreach (var fault in Read())
        {
            lock (Gate)
            {
                if (!Reported.Add(fault)) continue;
                Found.Add(fault);
            }

            fresh.Add(fault);
        }

        if (fresh.Count > 0) throw new TestWindowOnTheDeskException(string.Join(Environment.NewLine, fresh));
    }

    /// <summary>What is wrong now, read from Windows: nothing kept, nothing thrown.</summary>
    internal static IReadOnlyList<string> Read()
    {
        var mine = (uint)Environment.ProcessId;
        var desk = Desktop();
        var faults = new List<string>();
        var foreground = GetForegroundWindow();
        if (foreground != IntPtr.Zero)
        {
            GetWindowThreadProcessId(foreground, out var owner);
            if (owner == mine) faults.Add($"A test window took the keyboard (it is the foreground window): {Describe(foreground)}");
        }

        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var owner);
            if (owner == mine && IsWindowVisible(handle) && GetWindowRect(handle, out var at) && OnDesktop(at))
                faults.Add($"A test window is on the desktop: {Describe(handle)}; the desktop is {desk.Left},{desk.Top} {desk.Right - desk.Left}x{desk.Bottom - desk.Top}");
            return true;
        }, IntPtr.Zero);
        return faults;
    }

    /// <summary>Whether a rectangle (Windows' own units) shares any area with the real desktop, every monitor together.</summary>
    internal static bool OnDesktop(NativeRect at) => Intersects(at, Desktop());

    internal static bool Intersects(NativeRect a, NativeRect b)
        => a.Right > a.Left && a.Bottom > a.Top && a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    private static NativeRect Desktop()
    {
        int left = GetSystemMetrics(76 /* SM_XVIRTUALSCREEN */), top = GetSystemMetrics(77 /* SM_YVIRTUALSCREEN */);
        return new NativeRect { Left = left, Top = top, Right = left + GetSystemMetrics(78 /* SM_CXVIRTUALSCREEN */), Bottom = top + GetSystemMetrics(79 /* SM_CYVIRTUALSCREEN */) };
    }

    /// <summary>Where Windows has the window now, and its extended style (for the guard's own tests).</summary>
    internal static (NativeRect At, long ExtendedStyle) StateOf(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        GetWindowRect(handle, out var at);
        return (at, GetWindowLongPtr(handle, -20 /* GWL_EXSTYLE */).ToInt64());
    }

    private static string Describe(IntPtr handle)
    {
        var title = new StringBuilder(256);
        _ = GetWindowText(handle, title, title.Capacity);
        var kind = new StringBuilder(256);
        _ = GetClassName(handle, kind, kind.Capacity);
        GetWindowRect(handle, out var at);
        return $"'{title}' at {at.Left},{at.Top} {at.Right - at.Left}x{at.Bottom - at.Top} (class {kind}, process {Process.GetCurrentProcess().ProcessName} {Environment.ProcessId})";
    }

    private static void Quiet(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return;
        var style = GetWindowLongPtr(handle, -20 /* GWL_EXSTYLE */).ToInt64();
        var quiet = (style | 0x08000000L /* WS_EX_NOACTIVATE */ | 0x80L /* WS_EX_TOOLWINDOW */) & ~0x40000L /* WS_EX_APPWINDOW */;
        if (quiet != style) SetWindowLongPtr(handle, -20, new IntPtr(quiet));
    }

    private static IntPtr OnCbt(int code, IntPtr wParam, IntPtr lParam)
        => code is 5 /* HCBT_ACTIVATE */ or 9 /* HCBT_SETFOCUS */ ? new IntPtr(1) : CallNextHookEx(IntPtr.Zero, code, wParam, lParam);

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect { public int Left, Top, Right, Bottom; }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    private delegate bool EnumProc(IntPtr handle, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowsHookEx(int hook, HookProc procedure, IntPtr module, uint thread);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint process);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr handle, StringBuilder text, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr handle, StringBuilder text, int max);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr handle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr handle, int index, IntPtr value);
}

/// <summary>Thrown by <see cref="TestWindows.Check"/>: a test window reached the desktop or took the keyboard.</summary>
internal sealed class TestWindowOnTheDeskException : Exception
{
    public TestWindowOnTheDeskException(string message) : base(message) { }
}

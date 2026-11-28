#nullable enable
using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Runs an async test body on its own STA thread with a pumping Dispatcher, the way the app's UI
/// thread runs the PM Tools view models: awaits resume on that thread (DispatcherSynchronizationContext),
/// collection views accept the changes, and Dispatcher.InvokeAsync calls complete. A bare xUnit thread
/// has no pump, so an InvokeAsync there never runs. Fails the test when the body takes over
/// <paramref name="timeoutSeconds"/> (a deadlock), rather than hanging the run.
/// </summary>
internal static class UiThread
{
    internal static void Run(Func<Dispatcher, Task> body, int timeoutSeconds = 30)
    {
        ExceptionDispatchInfo? failure = null;
        var finished = false;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(TimeSpan.FromSeconds(timeoutSeconds), DispatcherPriority.Normal,
                (_, _) => frame.Continue = false, dispatcher);
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await body(dispatcher); finished = true; }
                catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); finished = true; }
                finally { frame.Continue = false; }
            }));
            Dispatcher.PushFrame(frame);
            timer.Stop();
            dispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(timeoutSeconds + 15)))
            throw new TimeoutException("UI-thread test body did not finish.");
        failure?.Throw();
        if (!finished) throw new TimeoutException($"UI-thread test body did not finish in {timeoutSeconds} s (deadlock?).");
    }
}

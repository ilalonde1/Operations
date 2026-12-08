using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Xml.Linq;
using Kor.Operations.Services;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Hosts the real Standard Details window, built from THIS checkout, on the installed app's own connections, for a UI
/// Automation walk from outside the process (UIA to drive it, PrintWindow to capture it). Off unless KOR_SD_UI_HOST names a
/// stop file; it then shows the window, off-screen and not activated, and runs until that file exists,
/// at most 20 minutes.
///
/// WHY: the app itself cannot be started beside the installed one - Kor.Operations.App takes a session-wide single-instance
/// mutex ("Kor.Transmittals.SingleInstance.Mutex") and a second copy forwards its arguments and exits - so a worktree build
/// is walked here instead, the same window class, the same live database. The host has what the app has for this user - the
/// promoter (write) login and the installed app's role lists - so the window offers the gatekeeper's controls; the walk
/// must not press Approve, Reject, Publish, Save layout, Add to set / Update in set, and this host cannot stop it. Off-screen
/// windows paint blank to PrintWindow, so the walk moves the window onto the screen (not activated) to capture it.
/// Covers nothing by itself: it is a host. Does not cover: HomeWindow, sign-in, the pipe server.
/// A same-class fault it would NOT catch: anything only App.OnStartup wires (the host builds the three option sets the window
/// reads, as StandardDetailsLiveRenderTests does).
/// </summary>
[Trait("Speed", "Slow")]
[Collection("One WPF Application per test process")]
public sealed class StandardDetailsUiHostTests
{
    [Fact]
    public void Hosts_the_window_for_a_ui_automation_walk()
    {
        var stopFile = Environment.GetEnvironmentVariable("KOR_SD_UI_HOST");
        if (string.IsNullOrWhiteSpace(stopFile) || !File.Exists(StandardDetailsLiveRenderTests.InstalledConfig))
        {
            return;
        }

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Kor.Operations.App;component/Themes/KorTheme.xaml", UriKind.Absolute),
                });
                var config = XDocument.Load(StandardDetailsLiveRenderTests.InstalledConfig);
                AppServices.Initialize(StandardDetailsLiveRenderTests.BuildServices(config, withPromoter: true));
                // The roles: SecurityGroupAccess reads SecurityGroup.<role>.Members from the process's appSettings, which in a
                // testhost are not the app's. Copy the installed app's, so the window offers exactly what the app offers this
                // user (the gatekeeper's office sets need the publisher role). This changes process-wide state: it is only done
                // when KOR_SD_UI_HOST is set, and the host is run alone (--filter on this class), never beside other tests.
                var settings = System.Configuration.ConfigurationManager.AppSettings;
                typeof(System.Collections.Specialized.NameObjectCollectionBase)
                    .GetProperty("IsReadOnly", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(settings, false);
                foreach (var add in config.Descendants("appSettings").Elements("add"))
                {
                    var key = (string?)add.Attribute("key") ?? "";
                    if (key.StartsWith("SecurityGroup.", StringComparison.Ordinal)) settings.Set(key, (string?)add.Attribute("value") ?? "");
                }

                var window = new StandardDetailsWindow
                {
                    Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                var until = DateTime.UtcNow.AddMinutes(20);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                var frame = new DispatcherFrame();
                timer.Tick += (_, _) =>
                {
                    if (File.Exists(stopFile) || DateTime.UtcNow > until) frame.Continue = false;
                };
                timer.Start();
                Dispatcher.PushFrame(frame);
                timer.Stop();
                foreach (Window open in Application.Current.Windows) open.Close();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(21)), "The UI host did not stop.");
        Assert.True(failure is null, $"The UI host failed: {failure}");
    }
}

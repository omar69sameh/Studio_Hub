using System.IO;
using System.Windows;
using System.Windows.Threading;
using Xunit;

namespace StudioHub.UiTests;

[CollectionDefinition("Desktop alerts", DisableParallelization = true)]
public sealed class DesktopAlertsCollection { }

[Collection("Desktop alerts")]
public sealed class MinimizedNotificationTests
{
    [Fact]
    public void MinimizedWindowAnnouncesNewLeaveRequest()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var folder = Directory.CreateTempSubdirectory("StudioHub-alerts-");
            var previous = Environment.GetEnvironmentVariable("STUDIO_HUB_DEMO_DATA");
            try
            {
                Environment.SetEnvironmentVariable("STUDIO_HUB_DEMO_DATA", Path.Combine(folder.FullName, "login.json"));
                TestAccounts.Seed(Path.Combine(folder.FullName, "login.json"));
                var app = new App();
                app.InitializeComponent();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                using var store = new DemoStore(Path.Combine(folder.FullName, "alerts.json"));
                var admin = store.Accounts.First(member => member.Role == DemoRole.Admin);
                var designer = store.Accounts.First(member => member.Role == DemoRole.Designer);
                var window = new MainWindow(store, admin, () => { }) { WindowState = WindowState.Minimized };
                window.Show();
                var frame = new DispatcherFrame();
                var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                var started = DateTime.UtcNow;
                var sent = false;
                clock.Tick += (_, _) =>
                {
                    if (!window.IsLoaded && DateTime.UtcNow - started < TimeSpan.FromSeconds(5)) return;
                    if (!sent)
                    {
                        var today = DemoStore.CairoToday();
                        store.RequestLeave(designer, today, today, "", null);
                        sent = true;
                    }
                    if (window.UnreadPopup.Visibility == Visibility.Visible || DateTime.UtcNow - started > TimeSpan.FromSeconds(24))
                        frame.Continue = false;
                };
                clock.Start();
                Dispatcher.PushFrame(frame);
                clock.Stop();
                Assert.Equal(WindowState.Minimized, window.WindowState);
                Assert.Equal(Visibility.Visible, window.UnreadPopup.Visibility);
                Assert.Contains("1 unread", window.UnreadPopupTitle.Text);
                using var chime = typeof(MainWindow).Assembly.GetManifestResourceStream("StudioHub.Templates.Notice.wav");
                using var player = new System.Media.SoundPlayer(chime!);
                player.Load();
                Assert.True(player.IsLoadCompleted);
            }
            catch (Exception error) { failure = error; }
            finally
            {
                Application.Current?.Shutdown();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                Environment.SetEnvironmentVariable("STUDIO_HUB_DEMO_DATA", previous);
                try { folder.Delete(true); }
                catch (IOException error) { failure ??= error; }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(40)));
        Assert.Null(failure);
    }
}

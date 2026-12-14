using System.IO;
using System.Text.Json;
using System.Windows;

namespace StudioHub;

public partial class App : Application
{
    private DemoStore? store;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            store = new DemoStore(DemoStore.DefaultPath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            MessageBox.Show($"Studio Hub could not open its local demo data.\n\n{error.Message}",
                "Studio Hub", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        ShowLogin();
    }

    private void ShowLogin() => SwitchTo(() => new LoginWindow(OpenWorkspace));

    private void OpenWorkspace(DemoAccount account)
    {
        if (store is not null)
            SwitchTo(() => new MainWindow(store, account, ShowLogin));
    }

    private void SwitchTo(Func<Window> createWindow)
    {
        Window? previous = MainWindow;
        Window next = createWindow();
        MainWindow = next;
        next.Show();
        previous?.Close();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        store?.Dispose();
        base.OnExit(e);
    }
}

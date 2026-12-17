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

        if (e.Args is [DesignerStartup.Command, var personId])
        {
            var designer = store.Accounts.FirstOrDefault(item => item.PersonId == personId && item.Can(P.Downloads));
            if (designer != null)
            {
                try { store.DownloadAssignments(designer, DemoStore.DesignerRoot(designer)); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                { MessageBox.Show(error.Message, "Studio Hub downloads"); }
            }
            Shutdown();
            return;
        }
        ShowLogin();
    }

    private void ShowLogin() => SwitchTo(() => new LoginWindow(store!, OpenWorkspace));

    private void OpenWorkspace(DemoAccount account)
    {
        if (store is not null)
        {
            store.BeginSession(account);
            void SignOut()
            {
                store.EndSession();
                ShowLogin();
            }
            SwitchTo(() => account.IsSuperAdmin
                ? new DeveloperWindow(store, account, SignOut)
                : new MainWindow(store, account, SignOut));
        }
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
        store?.EndSession();
        store?.Dispose();
        base.OnExit(e);
    }
}

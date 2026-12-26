using System.IO;
using System.Text.Json;
using System.Windows;

namespace StudioHub;

public partial class App : Application
{
    private DemoStore? store;
    private PracticeSession? practice;
    internal static bool Practicing => Current is App { practice: not null };

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            if (e.Args is ["--practice"])
            {
                practice = new PracticeSession();
                practice.Prepare();
            }
            store = new DemoStore(DemoStore.DefaultPath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            MessageBox.Show($"Briefcase could not open its local demo data.\n\n{error.Message}",
                "Briefcase", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        if (e.Args is [DesignerStartup.Command, var personId])
        {
            var designer = store.Accounts.FirstOrDefault(item => item.PersonId == personId && !store.Suspended(personId) && !store.NeedsPasswordChange(item) && item.Can(P.Downloads));
            if (designer != null)
            {
                try { store.DownloadAssignments(designer, DemoStore.DesignerRoot(designer)); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                { store.ReportError("Downloads", error); MessageBox.Show(error.Message, "Briefcase downloads"); }
            }
            Shutdown();
            return;
        }
        try { store.PruneProgress(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { store.ReportError("Progress retention",error); }
        store.TrackBuild();
        DispatcherUnhandledException += (_, args) => store.ReportError("Desktop", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) store.ReportError("Runtime", ex);
        };
        void Backup()
        {
            try { store.DailyBackup(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            { store.ReportError("Daily backup", error); }
        }
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        timer.Tick += (_, _) => Backup();
        timer.Start();
        Backup();
        ShowLogin();
    }

    private void ShowLogin() => SwitchTo(() => new LoginWindow(store!, OpenWorkspace, practice));

    private void OpenWorkspace(DemoAccount account)
    {
        if (store is not null)
        {
            store.BeginSession(account);
            try { store.AutoArrive(account); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
            {
                store.ReportError("Automatic arrival", error);
                MessageBox.Show("Couldn’t confirm your arrival. Sign in again or contact your manager.", "Attendance");
            }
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
        if (practice != null) next.Title += "  |  TEST SESSION - temporary data";
        MainWindow = next;
        next.Show();
        previous?.Close();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        store?.EndSession();
        store?.Dispose();
        try { practice?.Dispose(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Temporary test files could not be removed. {ex.Message}", "Briefcase test session");
        }
        base.OnExit(e);
    }
}

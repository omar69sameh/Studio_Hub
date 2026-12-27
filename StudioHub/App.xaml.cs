using System.IO;
using System.Text.Json;
using System.Windows;
using Briefcase.Central;

namespace StudioHub;

public partial class App : Application
{
    private DemoStore? store;
    private PracticeSession? practice=null;
    private Uri? endpoint;
    internal static bool Practicing => Current is App { practice: not null };

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
#if BRIEFCASE_STUDIO
        Environment.SetEnvironmentVariable("BRIEFCASE_UI_PROFILE",null);
        Environment.SetEnvironmentVariable("BRIEFCASE_NATIVE_TEST",null);
#else
        if (e.Args is ["--central-local"] && Guid.TryParse(Environment.GetEnvironmentVariable("BRIEFCASE_UI_PROFILE"),out _))
        {
            MainWindow = new CentralWindow();
            MainWindow.Show();
            return;
        }
#endif
#if BRIEFCASE_PILOT && !BRIEFCASE_STUDIO
        // ClickOnce replaces its versioned executable folder. Keep pilot state outside it.
        Environment.SetEnvironmentVariable("STUDIO_HUB_DEMO_DATA", Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BriefcasePilot", "Workspace", "projects.json"));
#endif
        try
        {
#if BRIEFCASE_STUDIO
            endpoint=StudioOrigin(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Briefcase","SharedService",null));
#else
            if (e.Args is ["--practice"])
            {
                practice = new PracticeSession();
                practice.Prepare();
            }
            if(practice==null && Guid.TryParse(Environment.GetEnvironmentVariable("BRIEFCASE_UI_PROFILE"),out _) &&
                Environment.GetEnvironmentVariable("BRIEFCASE_NATIVE_TEST")=="1")
                endpoint=new Uri("http://127.0.0.1:5187/");
            else if(practice==null && Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Briefcase","SharedService",null) is {} setting)
            {
                if(!Uri.TryCreate(setting as string,UriKind.Absolute,out endpoint)||endpoint.Scheme!="https")
                    throw new ArgumentException("Invalid studio service address.");
            }
#endif
            if(endpoint!=null)
            {
                InstallSharedDiagnostics();
                ShowLogin();
                return;
            }
#if BRIEFCASE_STUDIO
            throw new ArgumentException("Ask IT to configure the studio service.");
#else
            store = new DemoStore(DemoStore.DefaultPath);
            if (store.CreatedLocalAccounts && e.Args is not [DesignerStartup.Command, _])
                MessageBox.Show($"This new local sample workspace uses a temporary sign-in password. Save it now. This message appears only once.\n\n{DemoStore.LocalSeed.Password}",
                    "Briefcase · Local setup", MessageBoxButton.OK, MessageBoxImage.Information);
#endif
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or System.Security.SecurityException)
        {
            MessageBox.Show($"Briefcase could not open your workspace.\n\n{error.Message}",
                "Briefcase", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

#if !BRIEFCASE_STUDIO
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
#endif
    }

    private void ShowLogin() => SwitchTo(() =>
    {
        var login=new LoginWindow(store!, OpenWorkspace, practice){Endpoint=endpoint};
        if(endpoint!=null)login.StudioLabel();
        return login;
    });

    internal async Task Connect(LoginWindow login,Uri service,string name,string password)
    {
        var client=new Workspace(service,DeviceIdentity.Load(service.Scheme=="https"?service:null));
        login.DeviceCode=client.DeviceCode;
        bool handedOff=false;
        DemoStore? pending=null;
        try
        {
            var session=await client.SignIn(new(name,password));
            if(!login.IsVisible)return;
            diagnosticsDirectory=SharedDiagnostics.Folder(service,session.Name);
            if(!session.MustChange)_=SharedDiagnostics.Flush(client,diagnosticsDirectory);
            if(session.MustChange||session.Role=="Developer")
            {
                var panel=new CentralWindow(service,client){Title="Briefcase",WindowState=WindowState.Maximized};
                handedOff=true;
                panel.Loaded+=async (_,_)=>await panel.Accept(session);
                login.Hide();
                try{panel.ShowDialog();}
                finally{login.Show();login.LoginStatus.Text="";}
                return;
            }
            var state=await client.Pull(-1)??throw new IOException();
            if(((P)state.People.Single(x=>x.Login==session.Name).Permissions).HasFlag(P.Attendance))
                await client.Clock("arrival");
            pending=DemoStore.EmptyNetworkStore();
            var actor=pending.Attach(client,session,state,await DemoStore.ReadShifts(client));
            if(!login.IsVisible)return;
            store=pending;
            OpenWorkspace(actor);
            handedOff=true;
        }
        finally
        {
            if(!handedOff){pending?.Dispose();client.Dispose();}
            if(store==null)diagnosticsDirectory=null;
        }
    }

    private void OpenWorkspace(DemoAccount account)
    {
        if (store is not null)
        {
            store.BeginSession(account);
            try { if(!store.Connected)store.AutoArrive(account); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
            {
                store.ReportError("Automatic arrival", error);
                MessageBox.Show("Couldn’t confirm your arrival. Sign in again or contact your manager.", "Attendance");
            }
            void SignOut()
            {
                diagnosticsDirectory=null;
                store.EndSession();
                if(store.Connected){var previous=store;store=null;previous.Disconnect();}
                ShowLogin();
            }
            SwitchTo(() => account.IsSuperAdmin
                ? new DeveloperWindow(store, account, SignOut)
                : new MainWindow(store, account, SignOut));
            if(store.Connected)store.AccessEnded+=SignOut;
        }
    }

    private void SwitchTo(Func<Window> createWindow)
    {
        Window? previous = MainWindow;
        Window next = createWindow();
#if BRIEFCASE_PILOT
        next.Title = "Briefcase";
#endif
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

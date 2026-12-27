using Briefcase.Central;
using Microsoft.Win32;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Document = Briefcase.Central.Document;

namespace StudioHub;

public partial class CentralWindow : Window
{
    readonly Workspace client;
    readonly System.Windows.Threading.DispatcherTimer checkAccess = new() { Interval=TimeSpan.FromSeconds(15) };
    Session? session;
    Item? selected;

    readonly bool fromLauncher;
    public CentralWindow(Uri? service=null,Workspace? signedIn=null)
    {
        InitializeComponent();
        fromLauncher=signedIn!=null;
        client=signedIn??(service==null?new Workspace(5187,DeviceIdentity.Load()):new Workspace(service,DeviceIdentity.Load(service)));
        if(service!=null)ServiceLabel.Text="Shared projects   ·   "+service.Authority;
        DeviceCode.Text=$"Device code   ·   {client.DeviceCode}";

        Lane.ItemsSource = new[] { Plan.Hold,Plan.Work,Plan.Variation,Plan.Done };
        checkAccess.Tick += CheckAccess;
        checkAccess.Start();
        Closed += async (_,_) => {
            checkAccess.Stop();
            ClearStudio();
            DisposeDashboard();
            try { if(session!=null)await client.Logout(); }
            catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException or ObjectDisposedException) {}
            finally {client.Dispose();}
        };
    }

    async void CheckAccess(object? sender,EventArgs e)
    {
        if (!IsEnabled || session==null || !IsVisible) return;
        var previous=session;
        bool active;
        try { active=await client.Active(); }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or ObjectDisposedException)
        { active=false; }
        if (!active && session==previous && IsEnabled && IsVisible)
        {
            ReturnToLogin();
            Message.Text="The server could not confirm access. Please sign in again.";
        }
    }

    async Task RecordFailure(string kind)
    {
        if(session==null)return;
        try { await client.Report(new(kind,"Projects")); }
        catch(Exception e) when(e is HttpRequestException or TaskCanceledException or ObjectDisposedException) { }
    }

    async Task Run(Func<Task> work,string kind="Application")
    {
        IsEnabled = false;
        Message.Text = "Working…";
        try { await work(); Message.Text = ""; }
        catch (HttpRequestException e)
        {
            if(e.StatusCode==null || (int)e.StatusCode>=500) _=RecordFailure(e.StatusCode==null?"Connection":kind);
            if (e.StatusCode==HttpStatusCode.Unauthorized && session!=null && PasswordBoxPage.Visibility!=Visibility.Visible)
                ReturnToLogin();
            Message.Text = e.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Check your password or sign in again. Access may have changed.",
                HttpStatusCode.TooManyRequests => "Too many attempts. Wait five minutes or ask the developer to reset your password.",
                HttpStatusCode.Forbidden when session==null => "This profile needs device approval. Ask the developer to check Devices.",
                HttpStatusCode.Conflict when session?.Role=="Developer" => "Name taken or access changed. Refresh before retrying.",
                HttpStatusCode.BadRequest when PasswordBoxPage.IsVisible => "Choose a different password of 12 to 128 characters.",
                HttpStatusCode.BadRequest when session?.Role=="Developer" => "Check the name, permissions or device owner.",
                HttpStatusCode.Conflict => "This version or fee changed. Refresh before trying again.",
                HttpStatusCode.BadRequest => "Check the project, agency, designer, deadline, fee and three-letter currency.",
                HttpStatusCode.Forbidden or HttpStatusCode.NotFound => "This action is unavailable. Refresh the project.",
                _ => "Shared projects are unavailable. Check the studio service and try again."
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TaskCanceledException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or System.Text.Json.JsonException)
        { if(e is not ArgumentException) _=RecordFailure(e is TaskCanceledException?"Connection":kind); Message.Text = e.Message; }
        finally { IsEnabled = true; }
    }

    void BackToLauncher(object sender,RoutedEventArgs e)=>Close();

    async void SignIn(object sender,RoutedEventArgs e) => await Run(async () =>
    {
        var login = new Login(Username.Text.Trim().ToLowerInvariant(),Secret.Password);
        Secret.Clear();
        session = await client.SignIn(login);
        await Enter();
    });

    internal Task Accept(Session active)=>Run(async ()=>{session=active;await Enter();});
    async Task Enter()
    {
        if(session==null)return;
        Account.Text = $"{session.Name}   ·   {session.Role}";
        Designer.ItemsSource = new[] { "Unassigned" }.Concat(session.Designers);
        NewButton.Visibility = session.Rights.HasFlag(Rights.Intake) ? Visibility.Visible : Visibility.Collapsed;
        LoginBox.Visibility = Visibility.Collapsed;
        if (session.MustChange) { PasswordPage(this,new RoutedEventArgs()); return; }
        PasswordButton.Visibility=Visibility.Visible;
        if (session.Role=="Developer")
        {
            try { await OpenDashboard(); }
            catch (Exception error)
            {
                ReturnToLogin();
                throw new ArgumentException("The developer dashboard could not open. "+error.Message);
            }
            return;
        }
        Board.Visibility = Visibility.Visible;
        StartStudio();
        await client.Clock("arrival");
        await Refresh(null);
    }

    async void Reload(object sender,RoutedEventArgs e) => await Run(()=>Refresh(selected?.Id));
    async Task Refresh(Guid? id)
    {
        var rows = await client.List() ?? [];
        if(session==null)return;
        ProjectPage.Visibility=Visibility.Visible;
        WorkspacePage.Visibility=Visibility.Collapsed;
        PageContent.Children.Clear();
        Rows.ItemsSource = rows;
        Rows.SelectedItem = rows.FirstOrDefault(x=>x.Id==id) ?? rows.FirstOrDefault();
        if (rows.Length==0) ShowProject(null);
    }

    void SelectProject(object sender,SelectionChangedEventArgs e)
    {
        if (Rows.SelectedItem is Item row) ShowProject(row);
    }

    void NewProject(object sender,RoutedEventArgs e)
    {
        Rows.SelectedIndex = -1;
        ShowProject(null);
    }

    void ShowProject(Item? row)
    {
        selected = row;
        var rights=session!.Rights;
        bool admin=rights.HasFlag(row==null ? Rights.Intake : Rights.Edit);
        bool review=rights.HasFlag(Rights.Review) && row?.Review=="Submitted";
        History.Children.Clear();
        Actions.Children.Clear();
        Feedback.Clear();
        Feedback.Visibility = review ? Visibility.Visible : Visibility.Collapsed;
        Fields.Visibility = admin ? Visibility.Visible : Visibility.Collapsed;
        Heading.Text = row==null ? (admin ? "New project" : "No projects yet") :
            $"{row.Plan.Title}   ·   {row.Review}   ·   v{row.Version}";
        var p = row?.Plan ?? new Plan("","",Plan.Hold,null,null,null,null);
        ProjectName.Text = p.Title;
        Agency.Text = p.Agency;
        Lane.SelectedItem = p.Status;
        Designer.SelectedItem = p.Designer ?? "Unassigned";
        Deadline.SelectedDate = p.Deadline?.ToDateTime(TimeOnly.MinValue);
        Fee.Text = p.Fee?.ToString() ?? "";
        Currency.Text = p.Currency ?? "EGP";
        Summary.Text = row==null ? (admin ? "In progress requires a designer, deadline and fee." : "Refresh after a handoff.") :
            $"{p.Agency}   ·   {p.Status}   ·   {p.Designer ?? "Unassigned"}   ·   {p.Deadline:dd MMM yyyy}" +
            (p.Fee!=null ? $"   ·   {p.Fee:N2} {p.Currency}   ·   {(row.Paid ? "Paid" : "Unpaid")}" : "");
        void Action(string label,string action)
        {
            var button = new Button { Content=label, Style=(Style)FindResource("Primary"), Margin=new Thickness(0,4,8,4) };
            button.Click += async (_,_) => await Run(()=>Save(action),action is "revise" or "submit" or "create"?"Upload":"Application");
            Actions.Children.Add(button);
        }
        if (admin) Action(row==null ? "Attach brief and create" : "Save changes",row==null ? "create" : "edit");
        if (row==null) return;
        if(row.Invoice!=null)Summary.Text+="   ·   "+row.Invoice;
        BriefPanel(row);
        if (rights.HasFlag(Rights.Revise)) Action("Revise brief","revise");
        if (rights.HasFlag(Rights.Submit) && p.Designer==session.Name && p.Status is Plan.Work or Plan.Variation && row.Review is "Draft" or "Changes requested")
            Action("Submit file","submit");
        if (review)
        {
            Summary.Text += "\nDescribe any changes below, or approve this version.";
            Action("Request changes","changes");
            Action("Approve","approve");
        }
        if (rights.HasFlag(Rights.Pay) && p.Status==Plan.Done && !row.Paid) Action("Record full payment","paid");
        foreach (var entry in row.History.Reverse())
        {
            History.Children.Add(new TextBlock { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,4),
                Text=$"v{entry.Version}   ·   {entry.At.ToLocalTime():dd MMM h:mm tt}   ·   {entry.Actor}   ·   {entry.Action}   {entry.Note}" });
            if (!rights.HasFlag(Rights.Files) || entry.FileName is null) continue;
            var button = new Button { Content="Save copy   ·   "+entry.FileName, Style=(Style)FindResource("Mint") };
            button.Click += async (_,_) => await Run(async () =>
            {
                var dialog = new SaveFileDialog { FileName=Path.GetFileName(entry.FileName) };
                if (dialog.ShowDialog(this)==true)
                    await File.WriteAllBytesAsync(dialog.FileName,await client.File(row.Id,entry.Version));
            },"Download");
            History.Children.Add(button);
        }
    }

    async Task Save(string action)
    {
        Plan? plan = null;
        if (action is "create" or "edit")
        {
            decimal? fee=null;
            if (!string.IsNullOrWhiteSpace(Fee.Text))
            {
                if (!decimal.TryParse(Fee.Text,out decimal value)) throw new ArgumentException("Enter a numeric fee.");
                fee=value;
            }
            plan=new(ProjectName.Text.Trim(),Agency.Text.Trim(),(string)Lane.SelectedItem,
                Designer.SelectedIndex<=0 ? null : (string)Designer.SelectedItem,
                Deadline.SelectedDate is DateTime date ? DateOnly.FromDateTime(date) : null,
                fee, fee==null ? null : Currency.Text.Trim().ToUpperInvariant());
        }
        Document? file=null;
        if (action is "create" or "revise" or "submit")
        {
            var dialog = new OpenFileDialog { Title="Choose a file" };
            if (dialog.ShowDialog(this)!=true) return;
            if (new FileInfo(dialog.FileName).Length is 0 or >16777216)
                throw new ArgumentException("Choose a non-empty test file up to 16 MiB.");
            file=new(dialog.SafeFileName,await File.ReadAllBytesAsync(dialog.FileName));
        }
        if (action=="changes" && string.IsNullOrWhiteSpace(Feedback.Text))
            throw new ArgumentException("Describe the requested changes first.");
        var result = action=="create" ? await client.Create(plan!,file!) :
            await client.Update(selected!.Id,new(selected.Version,action,plan,file,action=="changes" ? Feedback.Text : null));
        if(action is "create" or "revise") QueueAnalysis(result);
        await Refresh(result.Id);
    }
}

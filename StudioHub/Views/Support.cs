using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static StudioHub.WorkspaceDialogs;

namespace StudioHub;

public partial class MainWindow
{
    private void ReportProblem(object sender, RoutedEventArgs e)
    {
        ProfilePanel.Visibility = Visibility.Collapsed;
        var page = HomeNav.IsChecked==true || string.IsNullOrWhiteSpace(PageTitle.Text) ? "Home" : PageTitle.Text;
        var dialog = DialogWindow(this,"Report a problem",560,600);
        var body = WorkspaceDialogs.Body(dialog);
        WorkspaceDialogs.Text(body,"Report a problem",26);
        WorkspaceDialogs.Text(body,$"Saved locally for the developer with your name, time, page ({page}), Briefcase and Windows versions.");
        var description = FormText(body,"What happened?", "",115);
        description.Name="IssueDescription";
        description.MaxLength=2000;
        WorkspaceDialogs.Text(body,"Optional screenshot · Remove any sensitive information first.");
        var preview = new Image { MaxHeight=155, Margin=new Thickness(0,6,0,6) };
        var tools = new WrapPanel();
        body.Children.Add(tools);
        body.Children.Add(preview);
        var message = new TextBlock {TextWrapping=TextWrapping.Wrap, Foreground=System.Windows.Media.Brushes.Firebrick};
        body.Children.Add(message);
        void Action(Panel row,string label,Action run,string style)
        {
            var button = WorkspaceButton(label);
            button.Style=(Style)FindResource(style);
            row.Children.Add(button);
            button.Click+=(_,_)=>{
                message.Text="";
                try { run(); }
                catch (Exception ex) { message.Text=ex.Message; }
            };
        }
        Action(tools,"Choose screenshot",()=>{
            var file=new OpenFileDialog {Filter="Screenshot|*.png;*.jpg;*.jpeg"};
            if (file.ShowDialog(dialog)!=true) return;
            if (new FileInfo(file.FileName).Length>15000000) throw new ArgumentException("Choose an image under 15 MB.");
            preview.Source=WorkspaceDialogs.DecodeScreenshot(File.ReadAllBytes(file.FileName));
        },"Mint");
        Action(tools,"Remove",()=>preview.Source=null,"Quiet");
        var buttons=new WrapPanel { Margin=new Thickness(0,12,0,0) };
        body.Children.Add(buttons);
        Action(buttons,"Submit report",()=>{
            store.SubmitProblem(account,page,description.Text,preview.Source is BitmapSource source ? WorkspaceDialogs.EncodeScreenshot(source) : null);
            body.Children.Clear();
            WorkspaceDialogs.Text(body,"Report saved",24);
            WorkspaceDialogs.Text(body,"The developer can review your report in this workspace under Support.");
            Action(body,"Done",dialog.Close,"Primary");
        },"Primary");
        Action(buttons,"Cancel",dialog.Close,"Quiet");
        dialog.ShowDialog();
    }
}

public partial class DeveloperWindow
{
    private void PreviewAccess(DemoAccount member)
    {
        store.RequireDeveloper(account);
        var dialog=DialogWindow(this,"Preview access",680,680);
        var body=WorkspaceDialogs.Body(dialog);
        WorkspaceDialogs.Text(body,member.Name,28);
        var status = store.Suspended(member.PersonId) ? "Suspended · Sign-in blocked" :
            store.NeedsPasswordChange(member) ? "Password change required" : "Active";
        WorkspaceDialogs.Text(body,$"{member.RoleLabel} · {status} · Read only");
        var team=store.DirectReports(member);
        if (team.Length>0) WorkspaceDialogs.Text(body,"Leads " + string.Join(", ",team.Select(a=>a.Name)));
        var projects=store.Projects.Where(p=>MainWindow.HasProjectAccess(p,member)).ToArray();
        var scope=new Expander { Header=$"Project list access ({projects.Length})",
            Content=new TextBlock {Text=string.Join("\n",projects.Select(p=>$"{p.Id}   {p.Title}")),TextWrapping=TextWrapping.Wrap} };
        body.Children.Add(scope);
        WorkspaceDialogs.Text(body,"Permissions after sign-in. Assignments, review stages and device approval still apply.");
        foreach(var group in Permissions.List.GroupBy(i=>i.Group))
        {
            var granted=group.Where(i=>member.Can(i.Key)).ToArray();
            var card=new StackPanel();
            body.Children.Add(new Border { Style=(Style)FindResource("Card"), Child=card, Margin=new Thickness(0,10,0,0),Padding=new Thickness(16) });
            WorkspaceDialogs.Text(card,$"{group.Key}   {granted.Length}/{group.Count()}",18);
            foreach(var item in granted) WorkspaceDialogs.Text(card,"✓   "+item.Label);
            var blocked=group.Where(i=>!member.Can(i.Key)).Select(i=>i.Label).ToArray();
            if (blocked.Length>0) card.Children.Add(new Expander {Header=$"Unavailable ({blocked.Length})",
                Content=new TextBlock {Text=string.Join("\n",blocked),TextWrapping=TextWrapping.Wrap}});
        }
        dialog.ShowDialog();
    }

    private void ViewTicket(SupportTicket ticket)
    {
        var dialog=DialogWindow(this,"Problem details",780,640);
        var body=WorkspaceDialogs.Body(dialog);
        WorkspaceDialogs.Text(body,ticket.Employee+" · "+ticket.Page,24);
        WorkspaceDialogs.Text(body,$"{ticket.Status} · {DemoStore.InCairo(ticket.At):d MMM yyyy · h:mm tt} · Briefcase {ticket.Version} · {ticket.Platform}");
        WorkspaceDialogs.Text(body,ticket.Description,16);
        if (store.TicketImage(account,ticket.Id) is { } image)
        {
            try { body.Children.Add(new Image { Source=WorkspaceDialogs.DecodeScreenshot(image) }); }
            catch (Exception) { WorkspaceDialogs.Text(body,"Screenshot unavailable."); }
        }
        dialog.ShowDialog();
    }
}

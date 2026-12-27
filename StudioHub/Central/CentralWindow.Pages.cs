using Briefcase.Central;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.IO;

namespace StudioHub;

public partial class CentralWindow
{
    async Task Agenda()
    {
        var items=await client.List()??[];
        Page("Studio agenda",Agenda);
        var board=new System.Windows.Controls.Primitives.UniformGrid{Columns=4};
        PageContent.Children.Add(board);
        foreach(var lane in new[]{Plan.Work,Plan.Variation,Plan.Hold,Plan.Done})
        {
            var column=new StackPanel{Margin=new Thickness(4),Background=System.Windows.Media.Brushes.Transparent,AllowDrop=Can(Rights.Edit)};
            board.Children.Add(column);
            Caption(column,lane,true);
            column.Drop+=async (_,e)=>{
                if(e.Data.GetData(typeof(Item)) is Item row && items.Contains(row) && row.Plan.Status!=lane)
                    await Run(async ()=>{
                        var p=row.Plan with {Status=lane};
                        if(row.Invoice!=null)throw new ArgumentException("An invoiced project cannot change status.");
                        if(lane!=Plan.Hold && (p.Designer==null || lane!=Plan.Done && (p.Deadline==null||p.Fee==null)))
                        {
                            await Refresh(row.Id);
                            Lane.SelectedItem=lane;
                            throw new ArgumentException("Choose a designer and fill in any required deadline and fee. Save changes to confirm.");
                        }
                        if(lane==Plan.Done && MessageBox.Show(this,"Mark this project delivered today?","Complete project",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
                        await client.Update(row.Id,new(row.Version,"edit",p));
                        await Agenda();
                    });
            };
            foreach(var row in items.Where(x=>x.Plan.Status==lane && !(x.Delivered<DemoStore.CairoToday().AddDays(-6))).OrderBy(x=>x.Plan.Deadline))
            {
                var card=Card(column);
                var title=Caption(card,row.Plan.Title,true);
                if(Can(Rights.Edit))
                {
                    title.Cursor=System.Windows.Input.Cursors.SizeAll;
                    title.ToolTip="Drag the title to change status";
                    title.MouseMove+=(_,e)=>{if(e.LeftButton==System.Windows.Input.MouseButtonState.Pressed)DragDrop.DoDragDrop(title,row,DragDropEffects.Move);};
                }
                Caption(card,$"{row.Plan.Designer??"Unassigned"}   ·   {row.Plan.Deadline:dd MMM}");
                Link(card,"Open",()=>Refresh(row.Id));
            }
        }
        Caption(PageContent,"Meetings and checkpoints   ·   Cairo time",true);
        foreach(var pair in items.SelectMany(i=>(i.Schedule??[]).Select(a=>(i,a))).OrderBy(x=>x.a.Done).ThenBy(x=>x.a.At))
            AppointmentEditor(pair.i,pair.a);
        if(Can(Rights.Edit|Rights.Files) && items.Length>0)
        {
            var project=new ComboBox{ItemsSource=items,DisplayMemberPath="Plan.Title",SelectedItem=items.FirstOrDefault(i=>i.Id==selected?.Id)??items[0]};
            Caption(PageContent,"Schedule for a project",true);
            PageContent.Children.Add(project);
            AppointmentEditor(null,null,project);
        }
    }
    void AppointmentEditor(Item? item,Appointment? entry,ComboBox? project=null)
    {
        var panel=Card(PageContent);
        var local=Local(entry?.At??DateTime.UtcNow.AddHours(1));
        if(item!=null)Caption(panel,$"{item.Plan.Title}   ·   {item.Plan.Designer??"Unassigned"}   ·   {entry!.Kind}   ·   {entry.Label}   ·   {local:dd MMM h:mm tt} {(entry.Done?"✓":"")}");
        if(!Can(Rights.Edit|Rights.Files))return;
        var controls=new WrapPanel();
        panel.Children.Add(controls);
        var kind=new ComboBox{ItemsSource=new[]{"Meeting","Checkpoint"},SelectedItem=entry?.Kind??"Meeting"};
        var label=new TextBox{Width=200,Text=entry?.Label??"",ToolTip="Title",MaxLength=200};
        var day=new DatePicker{SelectedDate=local.Date};
        var hour=new ComboBox{ItemsSource=Enumerable.Range(0,24).Select(h=>new DateTime(2000,1,1,h,0,0).ToString("h tt")),SelectedIndex=local.Hour};
        var minute=new ComboBox{ItemsSource=Enumerable.Range(0,60).Select(i=>i.ToString("D2")),SelectedIndex=entry==null?0:local.Minute};
        foreach(var field in new Control[]{kind,label,day,hour,minute}){field.Margin=new Thickness(3);controls.Children.Add(field);}
        async Task SaveEvent(string action,bool done)
        {
            var row=item??(Item)project!.SelectedItem;
            if(day.SelectedDate is not DateTime date || string.IsNullOrWhiteSpace(label.Text))throw new ArgumentException("Enter a title and date.");
            var at=TimeZoneInfo.ConvertTimeToUtc(date.Date.AddHours(hour.SelectedIndex).AddMinutes(minute.SelectedIndex),TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time"));
            await client.Update(row.Id,new(row.Version,action,Event:new(entry?.Id??Guid.NewGuid(),(string)kind.SelectedItem,label.Text.Trim(),at,done)));
            await Agenda();
        }
        Link(controls,entry==null?"Schedule":"Save",()=>SaveEvent("schedule",entry?.Done??false),true);
        if(entry==null)return;
        Link(controls,entry.Done?"Reopen":"Done",()=>SaveEvent("schedule",!entry.Done));
        Link(controls,"Cancel event",()=>MessageBox.Show(this,"Remove this event?","Agenda",MessageBoxButton.YesNo)==MessageBoxResult.Yes?SaveEvent("cancel",false):Task.CompletedTask);
    }

    bool teamReport;
    async Task Reports()
    {
        var rows=await client.ReportRows(period)??[];
        Page("Reports",Reports,true);
        var mode=new ComboBox{ItemsSource=new[]{"Agencies & clients","Team performance"},SelectedIndex=teamReport?1:0};
        tools!.Children.Add(mode);
        var person=new ComboBox{ItemsSource=new[]{"All designers"}.Concat(rows.Select(x=>x.Designer).OfType<string>().Distinct().Order()),SelectedIndex=0};
        tools.Children.Add(person);
        var results=new StackPanel();
        PageContent.Children.Add(results);
        MonthRow[] VisibleRows()=>rows.Where(x=>!teamReport || person.SelectedIndex==0 || x.Designer==(string)person.SelectedItem).ToArray();
        Link(tools,"Export Excel",()=>{SaveExcel(teamReport?"Team performance":"Agencies and clients",path=>DemoStore.ExportShared(path,VisibleRows(),teamReport));return Task.CompletedTask;});
        void Render()
        {
            teamReport=mode.SelectedIndex==1;
            person.Visibility=teamReport?Visibility.Visible:Visibility.Collapsed;
            results.Children.Clear();
            if(VisibleRows().Length==0)Caption(results,"No projects for this month.");
            foreach(var group in VisibleRows().GroupBy(x=>teamReport?x.Designer??"Unassigned":x.Agency))
            {
                Caption(results,$"{group.Key}   ·   {group.Count()} projects   ·   {group.Count(x=>x.Delivered>=period && x.Delivered<period.AddMonths(1))} delivered this month",true);
                foreach(var original in group)
                {
                    var row=original;
                    var card=Card(results);
                    Caption(card,$"{row.Title}   ·   {row.Agency}   ·   {row.Designer??"Unassigned"}   ·   {row.Status}");
                    var n=row.Notes??new("","","");
                    var comments=teamReport?n.Team:n.Agency;
                    if(session!.Role!="Admin"||!Can(Rights.Edit)){Caption(card,n.Feedback+"   "+comments);continue;}
                    var bar=new WrapPanel();
                    card.Children.Add(bar);
                    var feedback=new ComboBox{ItemsSource=new[]{"No feedback","Positive","Negative"},SelectedItem=n.Feedback==""?"No feedback":n.Feedback};
                    var notes=new TextBox{Text=comments,Width=380,MaxLength=2000,ToolTip="Additional notes for this report"};
                    bar.Children.Add(feedback);bar.Children.Add(notes);
                    Link(bar,"Save",async ()=>{
                        var updated=new ReportNotes(feedback.SelectedIndex==0?"":(string)feedback.SelectedItem,teamReport?n.Agency:notes.Text,teamReport?notes.Text:n.Team);
                        var saved=await client.Update(row.Id,new(row.Version,"notes",Notes:updated));
                        var index=Array.IndexOf(rows,row);
                        rows[index]=row=row with {Version=saved.Version,Notes=updated};
                    });
                }
            }
        }
        mode.SelectionChanged+=(_,_)=>Render();
        person.SelectionChanged+=(_,_)=>Render();
        Render();
    }

    async Task Invoices()
    {
        var rows=await client.List()??[];
        var bills=await client.Bills()??[];
        Page("Monthly invoices",Invoices);
        var groups=rows.Where(x=>x.Delivered!=null && x.Invoice==null && !x.Paid && x.Plan.Fee!=null)
            .GroupBy(x=>(x.Plan.Agency,x.Plan.Currency,Month:x.Delivered!.Value.AddDays(1-x.Delivered.Value.Day))).ToArray();
        if(groups.Length==0)Caption(PageContent,"No delivered projects with an approved fee awaiting invoice.");
        foreach(var group in groups)
        {
            var card=Card(PageContent);
            Caption(card,$"{group.Key.Agency}   ·   {group.Key.Month:MMMM yyyy}   ·   {group.Key.Currency} {group.Sum(x=>x.Plan.Fee):N2}",true);
            var lines=group.Select(i=>new Line(i.Id,i.Version,i.Plan.Title,i.Plan.Fee!.Value)).ToArray();
            foreach(var line in lines)Caption(card,$"{line.Title}   ·   {line.Amount:N2}");
            Link(card,"Issue invoice & save PDF",async ()=>{
                var path=ChoosePdf("Monthly invoice");
                if(path==null)return;
                var bill=await client.Issue(lines);
                await Invoices();
                ExportBill(bill,path);
            },true);
        }
        Caption(PageContent,"Issued invoices",true);
        foreach(var bill in bills)
        {
            var card=Card(PageContent);
            Caption(card,$"{bill.Number}   ·   {bill.Agency}   ·   {bill.Month:MMMM yyyy}   ·   {bill.Currency} {bill.Lines.Sum(x=>x.Amount):N2}");
            Link(card,"Save PDF",()=>{if(ChoosePdf(bill.Number) is string path)ExportBill(bill,path);return Task.CompletedTask;});
        }
    }
    string? ChoosePdf(string number)
    {
        var picker=new SaveFileDialog{Filter="PDF|*.pdf",FileName=number+".pdf"};
        return picker.ShowDialog(this)==true?picker.FileName:null;
    }
    static void ExportBill(Bill bill,string path)
    {
        var lines=bill.Lines.Select(l=>new AgencyLine(l.Project.ToString(),l.Title,l.Amount,0,0)).ToArray();
        try{InvoicePdf.Export(new AgencyInvoice(bill.Agency,bill.Month,bill.Currency,lines,bill.Number,bill.Date),path);}
        catch(Exception ex){throw new IOException($"Invoice {bill.Number} is recorded. Check Word and the destination, then retry Save PDF under Issued invoices.",ex);}
    }
}

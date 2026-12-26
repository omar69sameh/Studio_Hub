using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Security.Cryptography;
using System.Text.Json;

namespace StudioHub;

// A practice run cannot take a path or reuse an existing workspace.
internal sealed class PracticeSession : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("Briefcase-practice-");
    internal string Password { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    internal DemoAccount[] Users { get; } =
    [
        new("designer@example.test","Bassel",DemoRole.Designer,"person-bassel"),
        new("ziad@example.test","Ziad",DemoRole.Admin,DemoAccount.AdminId),
        new("rashidi@example.test","Rashidi",DemoRole.Admin,"person-rashidi"),
        new("finance@example.test","Hossny",DemoRole.Accountant,"person-hossny"),
        new("creative@example.test","Harhash",DemoRole.Creative,"person-harhash"),
        new("developer@example.test","Developer",DemoRole.Developer,DemoAccount.DeveloperId)
    ];

    internal static DateOnly SampleDate
    {
        get
        {
            var date = DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
            while (!DemoStore.DefaultAttendanceDays.Contains(date.DayOfWeek)) date = date.AddDays(-1);
            return date;
        }
    }

    internal static BitmapSource PavilionSketch()
    {
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
        {
            var pen=new Pen(Brushes.SlateGray,1.4);
            dc.DrawRectangle(Brushes.WhiteSmoke,null,new Rect(0,0,640,360));
            var line=new Pen(Brushes.Gainsboro,.6);
            for(int x=0;x<640;x+=22) dc.DrawLine(line,new Point(x,0),new Point(x,360));
            for(int y=0;y<360;y+=22) dc.DrawLine(line,new Point(0,y),new Point(640,y));
            for(int i=-10;i<=10;i++) dc.DrawLine(pen,new Point(320+i*32,276),new Point(320+i*48,360));
            for(int y=276;y<360;y+=35) dc.DrawLine(pen,new Point(0,y),new Point(640,y));
            for(int r=216;r>=106;r-=11)
                dc.DrawGeometry(r==106?Brushes.LightSlateGray:Brushes.Gainsboro,pen,
                    Geometry.Parse($"M{320-r} 278V210A{r} {r} 0 0 1 {320+r} 210V278Z"));
            dc.DrawGeometry(Brushes.WhiteSmoke,pen,Geometry.Parse("M204 223H436V303Q320 322 204 303Z"));
            for(int x=206;x<=434;x+=6) dc.DrawLine(pen,new Point(x,225),new Point(x,303+9*Math.Sin((x-206)*Math.PI/228)));
            dc.DrawEllipse(Brushes.WhiteSmoke,pen,new Point(320,223),118,8);
            foreach(int x in new[]{89,551})
            {
                dc.PushTransform(new TranslateTransform(x,217));
                dc.DrawGeometry(Brushes.LightGray,pen,Geometry.Parse("M-31 0H31L20 61H-20Z"));
                for(int i=-4;i<=4;i++)
                {
                    dc.PushTransform(new RotateTransform(i*17));
                    dc.DrawGeometry(Brushes.Gainsboro,pen,Geometry.Parse($"M0 0Q-20 -105 0 -{100+(i+4)%3*23}Q17 -75 0 0Z"));
                    dc.Pop();
                }
                dc.Pop();
            }
        }
        var sketch=new RenderTargetBitmap(1280,720,192,192,PixelFormats.Pbgra32);
        sketch.Render(drawing);
        return sketch;
    }

    internal void Prepare()
    {
        var path = Path.Combine(folder.FullName,"projects.json");
        Environment.SetEnvironmentVariable("STUDIO_HUB_DEMO_DATA",path);
        File.WriteAllText(path,"[]");
        var access = new TeamAccess(Users.Select(a => DemoStore.CreateCredential(a,Password)).ToArray(),[]);
        File.WriteAllText(path+".accounts.json",JsonSerializer.Serialize(access));
        using var store = new DemoStore(path);
        var project = store.Create("Practice pavilion","Sample agency","Egypt",false,
            "Try a start image, then share a different image at departure.","",[],
            "Design a 6 x 4 m exhibition stand.\nArea: 24 m². Include a reception desk and a storage room.",null);
        store.Assign(project.Id, Users[0].Name, [], DemoStore.CairoToday().AddDays(2));
        var developer = Users.Single(a => a.IsSuperAdmin);
        store.BeginSession(developer);
        try { store.ConfigureProgress(developer,true,5,7,StudioPolicy.Defaults,true); }
        finally { store.EndSession(); }
        store.AddPracticeDay(Users[0], project.Id);
    }

    public void Dispose()
    {
        if (folder.Exists) folder.Delete(recursive:true);
    }
}

internal sealed partial class DemoStore
{
    internal void AddPracticeDay(DemoAccount designer, string project)
    {
        if (!App.Practicing || filePath != DefaultPath || LocalPolicy() is not { } policy)
            throw new InvalidOperationException("Sample activity requires a temporary test session.");
        var date = PracticeSession.SampleDate;
        var arrival = new DateTimeOffset(date.ToDateTime(new TimeOnly(10,15)));
        var at = arrival;
        var day = new WorkDay(designer.PersonId,date);
        void Add(int minutes, string app, string state)
        {
            day.Activity.Add(new(at, minutes*60, app, state, app=="Other" ? null : project));
            at = at.AddMinutes(minutes);
        }
        Add(135,"3ds Max","Design interaction");
        day.Changes.Add(new(at,project,".max"));
        Add(15,"3ds Max","Idle");
        Add(30,"—","Meeting (confirmed)");
        Add(45,"—","Away");
        Add(100,"D5 Render","Design interaction");
        day.Changes.Add(new(at,project,".d5"));
        Add(60,"—","Rendering (reported)");
        day.Changes.Add(new(at,project,".png",true));
        Add(20,"Other","Other interaction");
        Add(120,"Photoshop","Design interaction");
        day.Changes.Add(new(at,project,".psd"));
        void Picture(bool end, BitmapSource source)
        {
            var id=Guid.NewGuid();
            day.Shots.Add(new(end?at:arrival,project,end,"",id));
            Seal(WorkPath(designer.PersonId,date,policy.Days,id)!,WorkspaceDialogs.EncodeScreenshot(source));
        }
        Picture(false,PracticeSession.PavilionSketch());
        Picture(true,new BitmapImage(new Uri("pack://application:,,,/StudioHub;component/Brand/Atelier.png")));
        // Leave one older shift open, past the 7 AM cutoff even on early sign-ins.
        var missed = date.AddDays(-1);
        while (!DefaultAttendanceDays.Contains(missed.DayOfWeek)) missed = missed.AddDays(-1);
        RecordArrival(designer,new DateTimeOffset(missed.ToDateTime(DefaultShiftStart)));
        RecordArrival(designer,arrival);
        RecordDeparture(designer,at);
        Seal(WorkPath(designer.PersonId,date,policy.Days)!,JsonSerializer.SerializeToUtf8Bytes(day));
    }
}

using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Briefcase.Central;

public record Login(string Name, string Password);
public record Staff(string Login,string Email,string Name,string Id,string Role,long Permissions,int Number,string? Leader,bool Suspended);
public record NativeRow(string Key,long Version,string Data);
public record NativeState(long Revision,Staff[] People,NativeRow[] Rows);
[Flags]
public enum Rights
{
    None=0, AllProjects=1, Assigned=2, ReviewQueue=4, BillingQueue=8, Files=16,
    Intake=32, Edit=64, Revise=128, Submit=256, Review=512, Finance=1024, Pay=2048
}
public static class Access
{
    public static readonly Dictionary<string,Rights> Defaults = new()
    {
        ["Admin"]=Rights.AllProjects|Rights.Files|Rights.Intake|Rights.Edit|Rights.Revise|Rights.Review|Rights.Finance,
        ["Designer"]=Rights.Assigned|Rights.Files|Rights.Submit,
        ["Creative"]=Rights.ReviewQueue|Rights.Files|Rights.Review,
        ["Accountant"]=Rights.BillingQueue|Rights.Finance|Rights.Pay
    };
    public static bool Valid(Rights rights) => ((int)rights & ~4095)==0 &&
        (!rights.HasFlag(Rights.Pay) || rights.HasFlag(Rights.Finance)) &&
        (!rights.HasFlag(Rights.BillingQueue) || rights.HasFlag(Rights.Finance)) &&
        ((rights & (Rights.Intake|Rights.Edit))==0 || rights.HasFlag(Rights.AllProjects|Rights.Finance));
}
public record Session(string Name, string Role, string Token, string[] Designers, Rights Rights, bool MustChange,bool Progress=false);
public record Profile(string Name,string Role,Rights Rights,bool Suspended,int Revision,bool Lead=false,string? Leader=null,DateTime? LastLogin=null);
public record Device(Guid Id,string Label,string RequestedBy,string Mode,string? Owner,bool Primary,int Revision,DateTime Seen,bool Remote,string Platform,string Version,string[] Online,bool Progress=false);
public record PermissionPanel(Profile[] Members, Device[] Devices, string[] Events,long DatabaseBytes);
public record DeviceEdit(Guid Id,string Mode,string? Owner,int Revision,bool Remote=false,bool Progress=false);
public record AuditRow(string Key,DateTime At,string Actor,string Device,string Action,string Subject,string Result,
    string Kind,string[][] Changes,long? Issue=null);
public record Incident(long Id,string Category,string Actor,string Device,string Area,string Version,
    DateTime At,string State,int Revision,int Count);
public record IssueChange(long Id,string State,int Revision);
public record Fault(string Category,string Area,int DurationMs=0);
public record Measurement(DateTime At,float? Cpu,float? Memory,long? Free,long? Total,int Latency,int Connections,string Ollama);
public record Trend(DateOnly Day,double? Cpu,double? Memory);
public record AiSummary(int Total,int Failed,int? English,int? Arabic);
public record Health(Measurement? Latest,DateTime Started,Trend[] History,Incident[] Issues,AiSummary Ai,string[] Alerts,DateTime? LastBackup=null,string? PublishedVersion=null);
public record PasswordEdit(string Current,string Replacement);
public record Receipt(string? Temporary=null);
public record Plan(string Title, string Agency, string Status, string? Designer, DateOnly? Deadline,
    decimal? Fee, string? Currency)
{
    public const string Hold = "On hold", Work = "In progress projects",
        Variation = "In progress variations", Done = "Completed";
}
public record Document(string Name, byte[] Content);
public record Change(int Version, string Action, Plan? Plan = null, Document? File = null, string? Note = null,
    Appointment? Event=null, ReportNotes? Notes=null);
public record Entry(int Version, string Actor, string Action, DateTime At, string? FileName, string? Note);
public record BriefResult(int Source,string English,string? Arabic);
public record Appointment(Guid Id,string Kind,string Label,DateTime At,bool Done=false);
public record ReportNotes(string Feedback,string Agency,string Team);
public record Item(Guid Id, int Version, Plan Plan, string Review, bool Paid, Entry[] History,
    DateOnly? Delivered=null,string? Invoice=null,BriefResult? Analysis=null,Appointment[]? Schedule=null,ReportNotes? Notes=null);
public record Shift(string Name,DateOnly Day,DateTime Arrival,DateTime? Departure,DateTime? Proposed=null,string? ApprovedBy=null);
public record ExitEdit(string Name,DateOnly Day,DateTime Exit,bool Approve);
public record Line(Guid Project,int Version,string Title,decimal Amount);
public record Bill(string Number,DateOnly Date,string Agency,string Currency,DateOnly Month,Line[] Lines);
public record MonthRow(Guid Id,int Version,string Title,string Agency,string? Designer,string Status,
    DateOnly Received,DateOnly? Deadline,DateOnly? Delivered,ReportNotes? Notes,DateOnly? Submitted=null,int Rounds=0);

// Shared by the opt-in Windows client and the integration tests.
public sealed partial class Workspace : IDisposable
{
    readonly HttpClient http;
    public string DeviceCode { get; }
    public Workspace(int port, string deviceSecret, string? label=null)
        : this(new Uri($"http://127.0.0.1:{port}/"),deviceSecret,label) {}

    public Workspace(Uri endpoint, string deviceSecret, string? label=null)
    {
#if BRIEFCASE_STUDIO
        if(!endpoint.IsAbsoluteUri || endpoint.Scheme!="https" || endpoint.IsLoopback)
            throw new ArgumentException("Configure the HTTPS studio service.");
#endif
        if (!endpoint.IsAbsoluteUri || endpoint.UserInfo!="" || endpoint.Query!="" || endpoint.Fragment!="" ||
            endpoint.AbsolutePath!="/" || endpoint.Host=="" ||
            !(endpoint.Scheme=="https" || endpoint.Scheme=="http" && endpoint.Host=="127.0.0.1"))
            throw new ArgumentException("A trusted HTTPS service address is required.");
        DeviceCode=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Convert.FromHexString(deviceSecret)))[..12];
        http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = endpoint,
            Timeout = TimeSpan.FromSeconds(30)
        };
        http.DefaultRequestHeaders.Add("X-Platform",Uri.EscapeDataString(System.Runtime.InteropServices.RuntimeInformation.OSDescription));
        http.DefaultRequestHeaders.Add("X-Version",typeof(Workspace).Assembly.GetName().Version?.ToString());
        http.DefaultRequestHeaders.Add("X-Device-Key",deviceSecret);
        http.DefaultRequestHeaders.Add("X-Device-Name", Uri.EscapeDataString(label ?? Environment.MachineName));
    }

    public Task<Health?> HealthReport() => http.GetFromJsonAsync<Health>("access/health");
    public Task<AuditRow[]?> Activity(DateOnly start,DateOnly end) =>
        http.GetFromJsonAsync<AuditRow[]>($"access/activity?start={start:yyyy-MM-dd}&end={end:yyyy-MM-dd}");
    public Task<Receipt> ChangeIssue(IssueChange input) => Post<Receipt>("access/issue",input);
    public Task<Receipt> Report(Fault fault) => Post<Receipt>("telemetry",fault);
    public Task<PermissionPanel?> Panel() => http.GetFromJsonAsync<PermissionPanel>("access");
    public Task<Receipt> SaveMember(Profile input) => Post<Receipt>("access/member",input);
    public Task<Receipt> SaveDevice(DeviceEdit input) => Post<Receipt>("access/device",input);
    public Task<Receipt> SignOutMember(Profile input) => Post<Receipt>("access/signout",input);
    public Task<Receipt> Reset(Profile input) => Post<Receipt>("access/reset",input);
    public Task<Receipt> ChangePassword(string oldPassword,string password) =>
        Post<Receipt>("password",new PasswordEdit(oldPassword,password));

    async Task<T> Post<T>(string path, object value)
    {
        using var result = await http.PostAsJsonAsync(path, value);
        result.EnsureSuccessStatusCode();
        return (await result.Content.ReadFromJsonAsync<T>())!;
    }

    public async Task<Session> SignIn(Login login)
    {
        pendingFaults.Clear();
        http.DefaultRequestHeaders.Authorization = null;
        var session = await Post<Session>("login", login);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        return session;
    }
    public Task<Item[]?> List() => http.GetFromJsonAsync<Item[]>("projects");
    // Keep one signal per failure type during an outage. Never queue document data or retry a write here.
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> pendingFaults=new();
    int reporting;
    async Task FlushFaults()
    {
        if(pendingFaults.IsEmpty || System.Threading.Interlocked.Exchange(ref reporting,1)!=0)return;
        try
        {
            foreach(var kind in pendingFaults.Keys)
            {
                await Report(new(kind,"Projects")).ConfigureAwait(false);
                pendingFaults.TryRemove(kind,out _);
            }
        }
        catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException or ObjectDisposedException or System.Text.Json.JsonException or System.IO.IOException){}
        finally{System.Threading.Volatile.Write(ref reporting,0);}
    }

    async Task<T> Observe<T>(string kind,Func<Task<T>> operation)
    {
        try
        {
            var result=await operation().ConfigureAwait(false);
            _=FlushFaults();
            return result;
        }
        catch(Exception ex) when(ex is System.IO.IOException or TaskCanceledException or UnauthorizedAccessException or
            System.Text.Json.JsonException or HttpRequestException {StatusCode:null or System.Net.HttpStatusCode.RequestTimeout
            or System.Net.HttpStatusCode.Conflict or System.Net.HttpStatusCode.UnprocessableEntity or >= System.Net.HttpStatusCode.InternalServerError})
        {
            if(pendingFaults.TryAdd(kind,0))_=FlushFaults();
            throw;
        }
    }

    public Task<NativeState?> Pull(long after) => Observe("Sync",()=>http.GetFromJsonAsync<NativeState>($"desktop?after={after}"));
    public Task<long> Push(NativeRow[] changes) => Observe("Sync",()=>Post<long>("desktop",changes));
    public Task<int> ReserveProjectNumber() => Post<int>("desktop/number",new {});
    public async Task<bool> UploadPackage(string project,Guid id,string path)
    {
        using var stream=System.IO.File.OpenRead(path);
        await Upload(project,stream,id);
        return true;
    }
    public Task<byte[]> Package(Guid id)=>http.GetByteArrayAsync($"desktop/packages/{id}");
    public Task<Shift[]> Clock(string action) => Post<Shift[]>("attendance/"+action,new {});
    public Task<Shift[]?> AttendanceAll()=>http.GetFromJsonAsync<Shift[]>("desktop/shifts");
    public Task<Receipt> Correct(ExitEdit edit) => Post<Receipt>("attendance/correct",edit);
    public Task<Shift[]?> Attendance(DateOnly month) => http.GetFromJsonAsync<Shift[]>($"attendance/{month:yyyy-MM}-01");
    public Task<MonthRow[]?> ReportRows(DateOnly month) => http.GetFromJsonAsync<MonthRow[]>($"reports/{month:yyyy-MM}-01");
    public Task<Bill[]?> Bills() => http.GetFromJsonAsync<Bill[]>("invoices");
    public Task<Bill> Issue(Line[] lines) => Post<Bill>("invoices",lines);
    public Task<Receipt> Publish(Guid project,BriefResult summary) => Post<Receipt>($"projects/{project}/summary",summary);
    public Task<Item> Create(Plan plan, Document brief) => Post<Item>("projects", new Change(0,"create",plan,brief));
    public Task<Item> Update(Guid id, Change change) => Post<Item>($"projects/{id}",change);
    public Task<byte[]> File(Guid id, int version) => http.GetByteArrayAsync($"projects/{id}/files/{version}");
    public async Task<bool> Active()
    {
        using var result=await http.GetAsync("session");
        if(result.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)return false;
        result.EnsureSuccessStatusCode();
        return true;
    }
    public async Task Logout()
    {
        using var response = await http.DeleteAsync("session");
        response.EnsureSuccessStatusCode();
        http.DefaultRequestHeaders.Authorization = null;
    }
    public void Dispose() => http.Dispose();
}

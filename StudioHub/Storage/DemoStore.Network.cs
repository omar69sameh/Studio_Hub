using Briefcase.Central;
using System.IO;
using System.Net.Http;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace StudioHub;

internal sealed partial class DemoStore
{
    private Workspace? remote;
    private long cursor;
    private int generation;
    private readonly Dictionary<string,long> versions=new();
    readonly Dictionary<string,NativeRow> received=new();
    private Staff[] directory=[];
    private bool applying;
    bool progressEnabled;
    internal bool Connected=>remote!=null;
    internal async void Disconnect()
    {
        try{if(remote!=null)await remote.Logout();}
        catch(Exception e) when(e is HttpRequestException or ObjectDisposedException or TaskCanceledException){}
        finally{Dispose();}
    }
    internal event Action? RemoteChanged;
    internal event Action? AccessEnded;
    internal void Expire()=>AccessEnded?.Invoke();
    internal Task<bool> SessionActive()=>remote!.Active();
    internal DemoAccount Attach(Workspace client,Session session,NativeState state,Shift[] shifts)
    {
        remote=client;
        client.TransferProgress+=message=>FileProgress?.Invoke(message);
        progressEnabled=session.Progress;
        Apply(state);
        ApplyShifts(shifts);
        return AllAccounts.Single(a=>a.PersonId==directory.Single(p=>p.Login==session.Name).Id);
    }
    void ApplyShifts(Shift[] shifts)
    {
        var people=directory.ToDictionary(x=>x.Login);
        Attendance=shifts.Where(s=>people.ContainsKey(s.Name)).Select(s=>new AttendanceRecord(people[s.Name].Id,
            people[s.Name].Name,s.Day,InCairo(s.Arrival),s.Departure is {} d?InCairo(d):null,
            s.Proposed is {} p?InCairo(p):null,s.ApprovedBy==null?null:people.GetValueOrDefault(s.ApprovedBy)?.Id)).ToArray();
    }
    internal static async Task<Shift[]> ReadShifts(Workspace client)
        =>await client.AttendanceAll()??[];
    internal async Task Poll(Func<bool>? deferRefresh=null)
    {
        if(remote==null || sessionId==null)return;
        int start=generation;
        var state=await remote.Pull(cursor);
        if(start!=generation || sessionId==null || state==null || state.Revision==cursor)return;
        var shifts=await ReadShifts(remote);
        if(start!=generation || sessionId==null || deferRefresh?.Invoke()==true)return;
        var member=directory.Single(x=>x.Id==sessionId);
        if(!state.People.Contains(member)){AccessEnded?.Invoke();return;}
        var keys=state.Rows.Select(row=>row.Key).ToHashSet();
        var modified=state.Rows.Where(row=>!versions.TryGetValue(row.Key,out var v)||v!=row.Version)
            .Select(row=>row.Key).Concat(versions.Keys.Where(key=>!keys.Contains(key))).ToArray();
        bool rosterChanged=!directory.SequenceEqual(state.People);
        bool changed=modified.Length!=0 || rosterChanged;
        bool refreshWorkspace=rosterChanged || modified.Any(key=>!key.StartsWith("day:"));
        var prior=Attendance;
        if(changed)
        {
            // A change in team leadership can change the visible fields without a project edit.
            if(rosterChanged ||
                state.Rows.Any(row=>row.Data.Length==0 && (!received.TryGetValue(row.Key,out var cached)||cached.Version!=row.Version)))
            {
                state=await remote.Pull(-1)??throw new IOException();
                if(start!=generation||sessionId==null||deferRefresh?.Invoke()==true)return;
                if(!state.People.Contains(member)){AccessEnded?.Invoke();return;}
                refreshWorkspace=true;
            }
            Apply(state);
        }
        else cursor=state.Revision;
        ApplyShifts(shifts);
        // A designer's activity tick must not reset another person's open editors.
        if(refreshWorkspace||!prior.SequenceEqual(Attendance))RemoteChanged?.Invoke();
    }
    Dictionary<string,string> Sections()=>new()
    {
        ["agencies"]=AgenciesPath,["contracts"]=ContractsPath,["reviews"]=ReviewsPath,
        ["reports"]=ReportsPath,["rules"]=AdviserRulesPath
    };
    void Apply(NativeState state)
    {
        applying=true;
        try
        {
            directory=state.People;
            var members=directory.Select(p=>new MemberAccess(new(p.Email,p.Name,Enum.Parse<DemoRole>(p.Role),p.Id)
                {CustomPermissions=(P)p.Permissions},"","",EmployeeNumber:p.Number,Suspended:p.Suspended)).ToArray();
            access=new(members,directory.Where(p=>p.Leader!=null).GroupBy(p=>p.Leader)
                .Select(g=>new TeamLeader(directory.Single(a=>a.Login==g.Key).Id,g.Select(p=>p.Id).ToArray())).ToArray(),true);
            var sections=Sections();
            var existing=Projects.Concat(archived).ToDictionary(p=>"project:"+p.Id);
            var projects=new List<Project>();
            var people=new List<TeamProfile>();
            foreach(var removed in received.Keys.Except(state.Rows.Select(r=>r.Key)).ToArray())
            {
                if(removed.StartsWith("day:"))
                {
                    var day=JsonSerializer.Deserialize<RemoteDay>(received[removed].Data,JsonOptions)!;
                    foreach(var shot in day.Record.Shots)
                    {
                        if(WorkPath(day.Person,day.Day,null,shot.Image) is {} image)File.Delete(image);
                        uploadedImages.Remove(shot.Image);
                    }
                    if(WorkPath(day.Person,day.Day,null) is {} file)File.Delete(file);
                }
                received.Remove(removed);
            }
            foreach(var incoming in state.Rows)
            {
                var row=incoming.Data.Length==0?received[incoming.Key]:incoming;
                received[row.Key]=row;
                if(row.Key.StartsWith("day:"))
                {
                    if(versions.GetValueOrDefault(row.Key)==row.Version)continue;
                    var day=JsonSerializer.Deserialize<RemoteDay>(row.Data,JsonOptions)!;
                    var record=day.Record with {Reviews=day.Reviews};
                    if(record.Person!=day.Person||record.Day!=day.Day)throw new InvalidDataException();
                    Seal(WorkPath(day.Person,day.Day,30)!,JsonSerializer.SerializeToUtf8Bytes(record));
                    foreach(var pair in day.Images)
                    {
                        var imagePath=WorkPath(day.Person,day.Day,30,pair.Key)!;
                        if(!File.Exists(imagePath))Seal(imagePath,pair.Value);
                    }
                    uploadedImages.UnionWith(day.Images.Keys);
                }
                else if(row.Key.StartsWith("project:"))
                    projects.Add(incoming.Data.Length==0 && existing.TryGetValue(row.Key,out var cachedProject)
                        ? cachedProject : JsonSerializer.Deserialize<Project>(row.Data,NetworkJson(row.Key[8..]))!);
                else if(row.Key.StartsWith("person:"))
                    people.Add(JsonSerializer.Deserialize<TeamProfile>(row.Data,JsonOptions)!);
                else if(incoming.Data.Length!=0 && sections.TryGetValue(row.Key,out var path))
                    File.WriteAllText(path,row.Data);
            }
            archived=projects.Where(p=>p.ArchivedDemo||p.DeletedAt!=null).ToArray();
            Projects=projects.Where(p=>!p.ArchivedDemo&&p.DeletedAt==null).ToArray();
            WriteData(TeamPath,people);
            LoadTeam();
            LoadAdviserRules();
            contracts=null;agencies=null;
            versions.Clear();
            foreach(var row in state.Rows)versions[row.Key]=row.Version;
            cursor=state.Revision;
        }
        finally{applying=false;}
    }
    private T Send<T>(Func<Workspace,Task<T>> send)
    {
        if(sessionId==null)throw new IOException("Sign in again.");
        try{return Task.Run(()=>send(remote!)).GetAwaiter().GetResult();}
        catch(HttpRequestException ex)
        {
            throw new IOException(ex.StatusCode switch{
                System.Net.HttpStatusCode.Conflict=>"This record changed on another computer. Check the latest version and try again.",
                System.Net.HttpStatusCode.Forbidden=>"Your account cannot save this change.",
                System.Net.HttpStatusCode.RequestEntityTooLarge=>"This update exceeds the server transfer limit.",
                _=>"Could not confirm the save. Check the connection and the latest version before retrying."},ex);
        }
        catch(Exception ex) when(ex is TaskCanceledException or ObjectDisposedException or JsonException)
        {throw new IOException("Could not confirm the save. Check the connection before retrying.",ex);}
    }
    void PublishData<T>(string path,T value)
    {
        if(remote==null || applying)return;
        List<NativeRow> changes=[];
        void Add(string key,object data)=>changes.Add(new(key,versions.GetValueOrDefault(key),JsonSerializer.Serialize(data,data is Project project?NetworkJson(project.Id):JsonOptions)));
        if(path==filePath && value is IEnumerable<Project> projects)
        {
            var old=Projects.Concat(archived).ToDictionary(p=>p.Id);
            foreach(var p in projects)
                if(!ReferenceEquals(old.GetValueOrDefault(p.Id),p))Add("project:"+p.Id,p);
        }
        else if(path==TeamPath && value is IEnumerable<TeamProfile> people)
        {
            foreach(var p in people)if(!Team.Contains(p))Add("person:"+p.Id,p);
        }
        else if(path==AccessPath)throw new IOException("Use central account management.");
        else if(Sections().FirstOrDefault(p=>p.Value==path).Key is {} key)Add(key,value!);
        if(changes.Count==0)return;
        var version=Send(c=>c.Push(changes.ToArray()));
        foreach(var row in changes)
        {
            versions[row.Key]=version;
            received[row.Key]=row with {Version=version};
        }
        generation++;
    }
    internal static DemoStore EmptyNetworkStore()
    {
        using var identity=WindowsIdentity.GetCurrent();
        var user=identity.User??throw new UnauthorizedAccessException("Windows profile required.");
        var permissions=new DirectorySecurity();
        permissions.SetAccessRuleProtection(true,false);
        permissions.AddAccessRule(new FileSystemAccessRule(user,FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        var folder=Path.Combine(Path.GetTempPath(),"Briefcase-session-"+Guid.NewGuid().ToString("N"));
        new DirectoryInfo(folder).Create(permissions);
        var path=Path.Combine(folder,"projects.json");
        File.WriteAllText(path,"[]");
        File.WriteAllText(path+".accounts.json",JsonSerializer.Serialize(new TeamAccess([],[],true)));
        return new DemoStore(path){temporaryRoot=folder};
    }
    string? temporaryRoot;
    sealed record RemoteDay(string Person,DateOnly Day,WorkDay Record,Dictionary<Guid,byte[]> Images,List<ProgressReview> Reviews);
    readonly HashSet<Guid> uploadedImages=new();
    void PublishDay(WorkDay record)
    {
        if(remote==null)return;
        var key=$"day:{record.Day:yyyyMMdd}:{record.Person}";
        // The server keeps the original images. Subsequent activity updates only carry new shots.
        var images=record.Shots.Where(x=>!uploadedImages.Contains(x.Image))
            .ToDictionary(x=>x.Image,x=>Unseal(WorkPath(record.Person,record.Day,null,x.Image)!));
        var payload=new RemoteDay(record.Person,record.Day,record with {Reviews=[]},images,record.Reviews);
        var data=JsonSerializer.Serialize(payload,JsonOptions);
        versions[key]=Send(c=>c.Push([new(key,versions.GetValueOrDefault(key),data)]));
        uploadedImages.UnionWith(images.Keys);
        received[key]=new(key,versions[key],data);
        generation++;
    }
    void DisposeSession()
    {
        if(temporaryRoot==null)return;
        remote?.Dispose();
        try{Directory.Delete(temporaryRoot,true);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using Briefcase.Central;
using Xunit;

public class LauncherImport
{
    sealed class UnreadableUpload : MemoryStream
    {
        public override long Length => throw new IOException("Private sample path");
    }

    [LocalFact]
    public async Task FirstRunKeepsPasswordsAndLeadership()
    {
        int db=int.Parse(Environment.GetEnvironmentVariable("BRIEFCASE_LOCAL_PORT")!);
        string pw=Environment.GetEnvironmentVariable("BRIEFCASE_LOCAL_PASSWORD")!;
        string pass=Guid.NewGuid().ToString("N");
        object Member(string user,int role,bool suspended=false)
        {
            var salt=RandomNumberGenerator.GetBytes(16);
            var digest=Rfc2898DeriveBytes.Pbkdf2(pass,salt,600000,HashAlgorithmName.SHA256,32);
            return new {Account=new {Email=user+"@example.test",Name=user,PersonId=user=="director"?"person-ziad":user,Role=role},
                Salt=salt,PasswordHash=digest,Suspended=suspended};
        }
        var file=Path.GetTempFileName();
        try
        {
            var members=new[]{Member("app-developer",5),Member("director",0),Member("lead",1),Member("assistant",1),Member("off",2,true)};
            var contents=JsonSerializer.Serialize(new{Members=members,Leaders=new[]{new{PersonId="lead",MemberIds=new[]{"assistant"}}}});
            File.WriteAllText(file,contents);
            string device=new('D',64);
            for(int round=0;round<2;round++)
            {
                await using var app=await Central.Start(db,pw,launcherAccounts:round==0?file:null);
                int port=new Uri(app.Urls.Single()).Port;
                using var owner=new Workspace(port,device);
                Assert.Equal("Developer",(await owner.SignIn(new("app-developer@example.test",pass))).Role);
                var panel=(await owner.Panel())!;
                Assert.Equal(4,panel.Members.Length);
                Assert.Equal("lead",panel.Members.Single(x=>x.Name=="assistant").Leader);
                var pc=Assert.Single(panel.Devices);
                if(round==0)await owner.SaveDevice(new(pc.Id,"Studio",null,pc.Revision,Progress:true));
                using var staff=new Workspace(port,device);
                await Assert.ThrowsAsync<HttpRequestException>(()=>staff.SignIn(new("off@example.test",pass)));
                await Assert.ThrowsAsync<HttpRequestException>(()=>staff.SignIn(new("director@example.test","incorrect")));
                Assert.False((await staff.SignIn(new("director@example.test",pass))).MustChange);
                Assert.Equal("Designer",(await staff.SignIn(new("assistant@example.test",pass))).Role);
                var loaded=(await staff.Pull(-1))!;
                Assert.Equal("lead",loaded.People.Single(p=>p.Id=="assistant").Leader);
                Assert.DoesNotContain(pass,JsonSerializer.Serialize(loaded));
                using var reviewer=new Workspace(port,device);
                await reviewer.SignIn(new("director@example.test",pass));
                if(round==0)
                {
                    var shift=Assert.Single(await staff.Clock("arrival"));
                    var dayKey=$"day:{shift.Day:yyyyMMdd}:assistant";
                    var first=Guid.NewGuid();
                    var last=Guid.NewGuid();
                    var shots=new[]{new {Image=first,End=false,Project="SH-001"},new {Image=last,End=true,Project="SH-001"}};
                    var record=new {Person="assistant",Day=shift.Day,Shots=shots};
                    string Payload(Dictionary<Guid,byte[]> images,object[] reviews)=>JsonSerializer.Serialize(
                        new {Person="assistant",Day=shift.Day,Record=record,Images=images,Reviews=reviews});
                    var firstRev=await staff.Push([new(dayKey,0,Payload(new(){{first,[1,2]},{last,[3,4]}},[]))]);
                    var secondRev=await staff.Push([new(dayKey,firstRev,Payload(new(),[]))]);
                    var conflict=await Assert.ThrowsAsync<HttpRequestException>(()=>staff.Push([new(dayKey,firstRev,Payload(new(),[]))]));
                    Assert.Equal(System.Net.HttpStatusCode.Conflict,conflict.StatusCode);
                    // Changing the device policy invalidates the original developer session.
                    await owner.SignIn(new("app-developer@example.test",pass));
                    for(int retry=0;retry<40 && !(await owner.HealthReport())!.Issues.Any(i=>i.Category=="Sync");retry++)
                        await Task.Delay(100);
                    Assert.Contains((await owner.HealthReport())!.Issues,i=>i.Category=="Sync" && i.Actor=="assistant");
                    using var unreadable=new UnreadableUpload();
                    await Assert.ThrowsAsync<IOException>(()=>staff.Upload("SH-001",unreadable));
                    for(int retry=0;retry<40 && !(await owner.HealthReport())!.Issues.Any(i=>i.Category=="Upload");retry++)
                        await Task.Delay(100);
                    var report=(await owner.HealthReport())!;
                    Assert.Contains(report.Issues,i=>i.Category=="Upload" && i.Actor=="assistant" && i.Count==1);
                    Assert.DoesNotContain("Private sample path",JsonSerializer.Serialize(report));
                    var row=(await reviewer.Pull(-1))!.Rows.Single(r=>r.Key==dayKey);
                    using var day=JsonDocument.Parse(row.Data);
                    Assert.Equal(new byte[]{3,4},day.RootElement.GetProperty("Images").GetProperty(last.ToString()).GetBytesFromBase64());
                    var invalid=await Assert.ThrowsAsync<HttpRequestException>(()=>reviewer.Push([new(dayKey,secondRev,
                        Payload(new(),[new {Start=last,End=first,Reviewer="person-ziad"}]))]));
                    Assert.Equal(System.Net.HttpStatusCode.Forbidden,invalid.StatusCode);
                    await reviewer.Push([new(dayKey,secondRev,Payload(new(),[new {Start=first,End=last,Reviewer="person-ziad"}]))]);
                    await Assert.ThrowsAsync<HttpRequestException>(()=>staff.ReserveProjectNumber());
                }
                else
                {
                    var row=(await reviewer.Pull(-1))!.Rows.Single(r=>r.Key.StartsWith("day:"));
                    using var day=JsonDocument.Parse(row.Data);
                    Assert.Equal(1,day.RootElement.GetProperty("Reviews").GetArrayLength());
                    Assert.Equal(2,day.RootElement.GetProperty("Images").EnumerateObject().Count());
                }
                await app.StopAsync();
            }
            Assert.Equal(contents,File.ReadAllText(file));
        }
        finally { File.Delete(file); }
    }
}

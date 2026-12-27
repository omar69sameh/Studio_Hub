using Npgsql;
using Briefcase.Central;
using StudioHub;
using System.Text.Json;
using System.Security.Cryptography;

internal static class LauncherAccounts
{
    record Entry(DemoAccount Account,string Salt,string PasswordHash,bool Removed,bool MustChangePassword,bool Suspended,int EmployeeNumber=0);
    record Leader(string PersonId,string[] MemberIds);
    record DirectoryData(Entry[] Members, Leader[] Leaders);

    // Explicit provisioning of an empty local database. Never send credential records through the API.
    internal static async Task Import(NpgsqlConnection conn,string path)
    {
        using var file=File.OpenRead(path);
        var directory=await JsonSerializer.DeserializeAsync<DirectoryData>(file)??throw new InvalidDataException();
        var members=directory.Members.Where(x=>!x.Removed).ToArray();
        if(members.Count(x=>x.Account.IsSuperAdmin && !x.Suspended)!=1)
            throw new InvalidDataException("The workspace requires one active developer.");
        var names=members.ToDictionary(x=>x.Account.PersonId,x=>x.Account.IsSuperAdmin?"developer":
            x.Account.Email.Split('@')[0].ToLowerInvariant());
        if(names.Values.Distinct().Count()!=names.Count || names.Values.Any(n=>!IdentityService.ValidName(n)))
            throw new InvalidDataException("Resolve duplicate or unsupported sign-in aliases before import.");
        foreach(var m in members)
        {
            var a=m.Account;
            if(!Enum.IsDefined(a.Role) || a.Role==DemoRole.Developer && !a.IsSuperAdmin ||
                Convert.FromBase64String(m.Salt).Length!=16 || Convert.FromBase64String(m.PasswordHash).Length!=32)
                throw new InvalidDataException("Invalid account record.");
            var role=a.Role==DemoRole.Reviewer?"Creative":a.Role.ToString();
            var rights=Access.Defaults.GetValueOrDefault(role);
            if(a.CustomPermissions!=null)
            {
                var allowed=Rights.None;
                foreach(var (permission,right) in new[]{
                    (P.Projects,Rights.AllProjects),(P.Work,Rights.Assigned),(P.AssignedFinalReview,Rights.ReviewQueue|Rights.Review),
                    (P.ReviewFinal,Rights.Review),(P.Finance,Rights.BillingQueue|Rights.Finance),(P.Payments,Rights.Pay),
                    (P.Downloads,Rights.Files),(P.Intake,Rights.Intake),(P.Assign,Rights.Edit),(P.Brief,Rights.Revise),(P.Deliver,Rights.Submit)})
                    if(a.Can(permission))allowed|=right;
                rights&=allowed;
                if(!rights.HasFlag(Rights.AllProjects|Rights.Finance))rights&=~(Rights.Intake|Rights.Edit);
                if(!rights.HasFlag(Rights.Finance))rights&=~Rights.Pay;
            }
            await using var insert=new NpgsqlCommand("""
                INSERT INTO members(name,role,password_hash,rights,suspended,must_change,login_email,team_lead,desktop_profile)
                VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9::jsonb)
                """,conn);
            insert.Parameters.AddWithValue(names[a.PersonId]);
            insert.Parameters.AddWithValue(role);
            insert.Parameters.AddWithValue("desktop:"+m.Salt+":"+m.PasswordHash);
            insert.Parameters.AddWithValue((int)rights);
            insert.Parameters.AddWithValue(m.Suspended);
            insert.Parameters.AddWithValue(m.MustChangePassword);
            insert.Parameters.AddWithValue(a.Email.ToLowerInvariant());
            insert.Parameters.AddWithValue(directory.Leaders.Any(l=>l.PersonId==a.PersonId));
            insert.Parameters.AddWithValue(JsonSerializer.Serialize(new {a.PersonId,a.Name,Permissions=(long)a.EffectivePermissions,m.EmployeeNumber}));
            await insert.ExecuteNonQueryAsync();
        }
        foreach(var leader in directory.Leaders)
        foreach(var report in leader.MemberIds)
        {
            await using var set=new NpgsqlCommand("UPDATE members SET leader=$1 WHERE name=$2",conn);
            set.Parameters.AddWithValue(names[leader.PersonId]);
            set.Parameters.AddWithValue(names[report]);
            await set.ExecuteNonQueryAsync();
        }
    }

    internal static bool Matches(string stored,string password)
    {
        var fields=stored.Split(':');
        if(fields.Length!=3 || fields[0]!="desktop")return false;
        var actual=Rfc2898DeriveBytes.Pbkdf2(password,Convert.FromBase64String(fields[1]),600_000,HashAlgorithmName.SHA256,32);
        return CryptographicOperations.FixedTimeEquals(actual,Convert.FromBase64String(fields[2]));
    }
}

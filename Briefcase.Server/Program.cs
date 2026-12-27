using System.Net;
using System.Security.Cryptography;
using Briefcase.Central;
using Microsoft.AspNetCore.Identity;
using Npgsql;

if(args is ["--initialize" or "--serve" or "--health"])
{
    try { Environment.ExitCode=await Permanent.Run(args[0]); }
    catch(Exception error)
    {
        Console.Error.WriteLine($"Briefcase cannot start ({error.GetType().Name}). Check database health, credentials, initialization and service configuration.");
        Environment.ExitCode=1;
    }
    return;
}
#if BRIEFCASE_STUDIO
Console.Error.WriteLine("Choose --initialize, --serve or --health.");
Environment.ExitCode=1;
return;
#else
if(Environment.GetEnvironmentVariable("BRIEFCASE_CONTAINER")=="1")
    throw new InvalidOperationException("Select the permanent server entry point.");
var password = Environment.GetEnvironmentVariable("BRIEFCASE_LOCAL_PASSWORD");
if (string.IsNullOrWhiteSpace(password) || password.Length < 24)
    throw new InvalidOperationException("Start the isolated instance with Start-Central.ps1.");
await using var server = await Central.Start(int.Parse(Environment.GetEnvironmentVariable("BRIEFCASE_LOCAL_PORT")!), password, 5187, launcherAccounts:args.Contains("--launcher-accounts")?
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BriefcasePilot","Workspace","projects.json.accounts.json"):null);
if (args is ["--ui-test"] || args.Contains("--interactive"))
{
    Console.WriteLine(args[0]=="--ui-test" ? "Ready" : "Local workspace ready on 127.0.0.1:5187. Press Enter here to stop.");
    await Console.In.ReadLineAsync();
    await server.StopAsync();
}
else await server.WaitForShutdownAsync();
#endif

public static class Central
{
    public static async Task<WebApplication> Start(int dbPort, string password, int port = 0,
        Action<string,string>? created = null,string? launcherAccounts=null,Permanent? permanent=null)
    {
#if BRIEFCASE_STUDIO
        ArgumentNullException.ThrowIfNull(permanent);
#endif
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole();
        // Framework error reports can include request data or provider exception details.
        builder.Logging.AddFilter("Microsoft.AspNetCore",LogLevel.None);
        builder.Logging.AddFilter("Npgsql",LogLevel.None);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(permanent?.Container==true ? IPAddress.Any : IPAddress.Loopback, port);
            k.Limits.MaxRequestBodySize = 24 * 1024 * 1024;
        });
        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
        {
            Host = permanent?.Host??"127.0.0.1", Port = dbPort, Database = permanent?.Database??"postgres", Username = permanent?.User??"briefcase_lab",
            Password = password, SearchPath = "briefcase_lab", Pooling = true, Timeout = 5
        }.ConnectionString));
        builder.Services.AddHostedService<HealthSampler>();
        var app = builder.Build();
        try
        {
            var db = app.Services.GetRequiredService<NpgsqlDataSource>();
            var hasher = new PasswordHasher<string>();
#if !BRIEFCASE_STUDIO
            var roles = new Dictionary<string,string> {
                ["manager"]="Admin", ["admin"]="Admin", ["designer"]="Designer",
                ["designer2"]="Designer", ["creative"]="Creative", ["accounts"]="Accountant", ["developer"]="Developer"
            };
#endif
            await using (var conn = await db.OpenConnectionAsync())
            {
                await using var tx = await conn.BeginTransactionAsync();
                if(permanent!=null)
                {
                    await using var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(21423)",conn);
                    await gate.ExecuteNonQueryAsync();
                    if(!permanent.Initialize)
                    {
                        await using var check=new NpgsqlCommand("SELECT version FROM permanent_installation",conn);
                        if(await check.ExecuteScalarAsync() is not 1)throw new InvalidOperationException("Uninitialized database.");
                    }
                }
                using var sql = new StreamReader(typeof(Central).Assembly.GetManifestResourceStream("Briefcase.Server.Schema.sql")!);
                await using var setup = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS briefcase_lab; " + await sql.ReadToEndAsync(),conn);
                await setup.ExecuteNonQueryAsync();
                await using var mode=new NpgsqlCommand("SELECT EXISTS(SELECT FROM launcher_origin), EXISTS(SELECT FROM members)",conn);
                bool imported,exists;
                await using(var r=await mode.ExecuteReaderAsync())
                {
                    await r.ReadAsync();
                    imported=r.GetBoolean(0);exists=r.GetBoolean(1);
                }
                if(permanent!=null)
                {
                    if(permanent.Initialize)
                    {
                        if(exists || imported || launcherAccounts==null)
                            throw new InvalidOperationException("Account initialization requires a fresh database.");
                        await using var install=new NpgsqlCommand("""
                            CREATE TABLE permanent_installation(version int PRIMARY KEY CHECK(version=1));
                            INSERT INTO permanent_installation VALUES (1);
                            """,conn);
                        await install.ExecuteNonQueryAsync();
                    }
                    else if(!imported || !exists)throw new InvalidOperationException("Permanent account directory missing.");
                }
                if(launcherAccounts!=null && !imported)
                {
                    if(exists) throw new InvalidOperationException("Use a new workspace for launcher accounts.");
                    await LauncherAccounts.Import(conn,launcherAccounts);
                    await using var mark=new NpgsqlCommand("INSERT INTO launcher_origin VALUES(true)",conn);
                    await mark.ExecuteNonQueryAsync();
                    imported=true;
                }
#if !BRIEFCASE_STUDIO
                if(!imported && permanent==null)
                foreach (var (name,role) in roles)
                {
                    await using var insert = new NpgsqlCommand(
                        "INSERT INTO members(name,role,password_hash) VALUES ($1,$2,$3) ON CONFLICT DO NOTHING",conn);
                    var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(10));
                    insert.Parameters.AddWithValue(name);
                    insert.Parameters.AddWithValue(role);
                    insert.Parameters.AddWithValue(hasher.HashPassword(name,secret));
                    if (await insert.ExecuteNonQueryAsync() == 1)
                    {
                        if (created != null) created(name,secret);
                        else Console.WriteLine($"Local test login   {name}   {secret}");
                    }
                }
#endif
                await tx.CommitAsync();
            }
            if(permanent?.Initialize==true)return app;
            app.Use(async (context,next)=>{
                try{await next();}
                catch(OperationCanceledException) when(context.RequestAborted.IsCancellationRequested){context.Abort();}
                catch(Exception error)
                {
                    int status=error switch {
                        Microsoft.AspNetCore.Http.BadHttpRequestException bad=>bad.StatusCode,
                        NpgsqlException or System.Net.Sockets.SocketException or TimeoutException=>503,
                        _=>500
                    };
                    if(status>=500)app.Logger.LogError("Request failed {Trace} {Type} {Status}",context.TraceIdentifier,error.GetType().Name,status);
                    if(context.Response.HasStarted){context.Abort();return;}
                    context.Response.Clear();
                    context.Response.StatusCode=status;
                    context.Response.Headers.CacheControl="no-store";
                }
            });
            if(permanent!=null)Permanent.Readiness(app,db);
            new IdentityService(db,hasher).Configure(app);
            static Member User(HttpContext c) => (Member)c.Items["user"]!;
            Operations.Map(app,db,User);
            string fileRoot="/srv/files";
            if(permanent?.Container!=true)
            {
                await using var location=db.CreateCommand("SHOW data_directory");
                fileRoot=Path.GetFullPath(Path.Combine((string)(await location.ExecuteScalarAsync())!,"..","project-files"));
            }
            Desktop.Map(app,db,User,fileRoot);
            app.MapGet("/projects", (HttpContext c, NpgsqlDataSource source) => Projects.List(source,User(c)));
            app.MapGet("/projects/{id:guid}/files/{version:int}", (HttpContext c, Guid id,int version) =>
                Projects.Download(db,User(c),id,version));
            app.MapPost("/projects", (HttpContext c,Change change) => Projects.Save(db,User(c),null,change));
            app.MapPost("/projects/{id:guid}", (HttpContext c,Guid id,Change change) =>
                Projects.Save(db,User(c),id,change));
            await app.StartAsync();
            return app;
        }
        catch { await app.DisposeAsync(); throw; }
    }
}

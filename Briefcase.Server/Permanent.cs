using Npgsql;
using System.Net;

// The permanent entry point never reads the lab credentials or creates test users.
public sealed record Permanent(string Host, string Database, string User, bool Initialize, bool Container)
{
    internal static async Task<int> Run(string mode)
    {
        if(mode=="--health")
        {
            using var http=new HttpClient(new HttpClientHandler {UseProxy=false, AllowAutoRedirect=false})
                {Timeout=TimeSpan.FromSeconds(4)};
            try { return (await http.GetAsync("http://127.0.0.1:5187/ready")).IsSuccessStatusCode ? 0 : 1; }
            catch(Exception ex) when(ex is HttpRequestException or OperationCanceledException){return 1;}
        }
        var init=mode=="--initialize";
        var container=Environment.GetEnvironmentVariable("BRIEFCASE_CONTAINER")=="1";
        var options=new Permanent(container?"db":"127.0.0.1","briefcase","briefcase_app",init,container);
        string folder=container?"/run/secrets":Environment.GetEnvironmentVariable("BRIEFCASE_SECRET_DIR")
            ?? throw new InvalidOperationException("Supply a protected secret folder.");
        if(!Path.IsPathFullyQualified(folder))throw new InvalidOperationException("Absolute secret folder required.");
        var password=File.ReadAllText(Path.Combine(folder,"db_password")).TrimEnd('\r','\n');
        if(password.Length<32)throw new InvalidOperationException("Invalid database secret.");
        var port=container?5432:int.Parse(Environment.GetEnvironmentVariable("BRIEFCASE_DB_PORT")??"5432");
        await using var app=await Central.Start(port,password,5187,
            launcherAccounts:init?Path.Combine(folder,"accounts"):null,permanent:options);
        if(init)Console.WriteLine("Initialized the permanent workspace. Remove the temporary account import.");
        else await app.WaitForShutdownAsync();
        return 0;
    }

    internal static void Readiness(WebApplication app,NpgsqlDataSource source)
    {
        app.Use(async (context,next)=>
        {
            if(context.Request.Path!="/ready" || !HttpMethods.IsGet(context.Request.Method))
            {
                // Only the local TLS terminator can reach this loopback-bound service.
                // It must strip any client-supplied forwarding header and set the actual scheme.
                if((!context.Request.IsHttps && context.Request.Headers["X-Forwarded-Proto"].ToString()!="https") ||
                   context.Request.Headers["X-Briefcase-Network"].ToString() is not ("studio" or "remote"))
                {
                    context.Response.StatusCode=403;
                    return;
                }
                await next();
                return;
            }
            context.Response.Headers.CacheControl="no-store";
            try
            {
                await using var cmd=source.CreateCommand("SELECT 1 FROM permanent_installation WHERE version=1");
                cmd.CommandTimeout=3;
                context.Response.StatusCode=await cmd.ExecuteScalarAsync(context.RequestAborted) is int ? 204 : 503;
            }
            catch(Exception ex) when(ex is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException or OperationCanceledException)
            {context.Response.StatusCode=503;}
        });
    }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Briefcase.Central;
using Npgsql;
using NpgsqlTypes;

sealed class HealthSampler(NpgsqlDataSource db,ILogger<HealthSampler> logger) : BackgroundService
{
    readonly MachineHealth machine=new();
    DateTime cleanup;
    bool databaseOffline;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false})
            {Timeout=TimeSpan.FromSeconds(2),MaxResponseContentBufferSize=1024*1024};
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(15));
        do
        {
            try { await Sample(http,stop); }
            catch(OperationCanceledException) when(stop.IsCancellationRequested){return;}
            catch(Exception e) when(e is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException or IOException)
            {
                databaseOffline=true;
                logger.LogWarning("Database monitoring unavailable. Retrying in 15 seconds.");
            }
        } while(await timer.WaitForNextTickAsync(stop));
    }

    async Task Sample(HttpClient http,CancellationToken stop)
    {
        var container=Environment.GetEnvironmentVariable("BRIEFCASE_CONTAINER")=="1";
        var (cpu,memory,ollama)=container
            ? ((float?)null,(float?)null,"Workstation") : await machine.Read(http,stop);
        var sw=Stopwatch.StartNew();
        await using var conn=await db.OpenConnectionAsync(stop);
        await using var status=new NpgsqlCommand("SELECT count(*)::int FROM pg_stat_activity WHERE datname=current_database() AND state='active'",conn);
        var count=(int)(await status.ExecuteScalarAsync(stop))!;
        sw.Stop();
        long? free=null,totalBytes=null;
        await using var location=new NpgsqlCommand("SHOW data_directory",conn);
        // A remote database lives on another filesystem. Never report the API volume as its disk.
        var path=conn.Database=="postgres" ? await location.ExecuteScalarAsync(stop) as string : null;
        var root=container ? "/srv/files" : path==null ? null : Path.GetPathRoot(path);
        if(root!=null)
        {
            try
            {
                var drive=new DriveInfo(root);
                if(drive.IsReady){free=drive.AvailableFreeSpace;totalBytes=drive.TotalSize;}
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Project storage measurements unavailable.");
            }
        }
        await using var insert=new NpgsqlCommand("""
            INSERT INTO observations(cpu,memory,free_bytes,total_bytes,latency,connections,ollama)
            VALUES ($1,$2,$3,$4,$5,$6,$7)
            """,conn);
        insert.Parameters.AddWithValue(NpgsqlDbType.Real,(object?)cpu??DBNull.Value);
        insert.Parameters.AddWithValue(NpgsqlDbType.Real,(object?)memory??DBNull.Value);
        insert.Parameters.AddWithValue(NpgsqlDbType.Bigint,(object?)free??DBNull.Value);
        insert.Parameters.AddWithValue(NpgsqlDbType.Bigint,(object?)totalBytes??DBNull.Value);
        insert.Parameters.AddWithValue((int)sw.ElapsedMilliseconds);
        insert.Parameters.AddWithValue(count);
        insert.Parameters.AddWithValue(ollama);
        await insert.ExecuteNonQueryAsync(stop);
        if(databaseOffline)
        {
            await Monitoring.Report(db,new Member("server","Developer",Rights.None,false,0,"Server"),
                new Fault("Database","System"));
            databaseOffline=false;
        }
        if(DateTime.UtcNow<cleanup)return;
        await using var prune=new NpgsqlCommand("""
            WITH expired AS (
                DELETE FROM desktop_records WHERE expiry<=(now() AT TIME ZONE 'Africa/Cairo')::date RETURNING key
            ) UPDATE desktop_clock SET revision=revision+1 WHERE EXISTS(SELECT FROM expired);
            DELETE FROM observations WHERE at<now()-interval '30 days';
            DELETE FROM access_log WHERE at<now()-interval '1 year';
            DELETE FROM occurrences WHERE at<now()-interval '90 days';
            DELETE FROM incidents WHERE at<now()-interval '90 days';
            DELETE FROM ai_metrics WHERE at<now()-interval '30 days';
            """,conn);
        await prune.ExecuteNonQueryAsync(stop);
        cleanup=DateTime.UtcNow.AddHours(1);
    }
}
